using System.Net;
using System.Reflection;
using Amazon.S3;
using Amazon.S3.Model;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using S3Viewer.Models;

namespace S3Viewer.Services;

public sealed partial class S3Service
{
    private static readonly JsonSerializerSettings AdvancedJson = new()
    {
        Formatting = Formatting.Indented,
        NullValueHandling = NullValueHandling.Ignore,
        DefaultValueHandling = DefaultValueHandling.Ignore,
        MissingMemberHandling = MissingMemberHandling.Error,
        Converters = { new StringEnumConverter(), new AwsConstantClassConverter(), new AwsFilterPredicateConverter() }
    };

    // Object ACL JSON is a serialized GetACLResponse edited in place. Its response-only members
    // (ResponseMetadata, HttpStatusCode, ...) are stripped before strict deserialization so that
    // misspelled request members still fail instead of silently submitting an incomplete ACL.
    private static readonly string[] ObjectAclResponseOnlyMembers = typeof(GetACLResponse)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Select(property => property.Name)
        .Except(typeof(PutACLRequest).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => property.Name), StringComparer.Ordinal)
        .ToArray();

    private sealed record AdvancedHandler(
        Type RequestType,
        Func<S3Service, string, string, CancellationToken, Task<object?>> Read,
        Func<S3Service, string, string, object, CancellationToken, Task>? Write,
        Func<S3Service, string, string, CancellationToken, Task>? Delete);

    private static readonly IReadOnlyList<AdvancedOperationDescriptor> OperationList =
    [
        new("location", "Bucket location", "Overview", "Read the bucket's declared AWS location constraint.", true, false),
        new("acl", "Access control list", "Access", "Read and replace bucket ACL grants and canned ACL settings."),
        new("policy", "Bucket policy", "Access", "Read, save, or remove the JSON resource policy.", true, true, true),
        new("policyStatus", "Policy status", "Access", "Check whether the bucket policy is public.", true, false),
        new("publicAccessBlock", "Public access block", "Access", "Configure all four public access block controls.", true, true, true),
        new("ownership", "Object ownership", "Access", "Set object writer, bucket-owner preferred, or bucket-owner enforced ownership.", true, true, true),
        new("cors", "CORS", "Configuration", "Edit cross-origin resource sharing rules.", true, true, true),
        new("lifecycle", "Lifecycle", "Configuration", "Edit expiration, transition, noncurrent-version, and abort-multipart rules.", true, true, true),
        new("versioning", "Versioning", "Configuration", "Enable or suspend versioning and configure MFA delete."),
        new("encryption", "Default encryption", "Configuration", "Configure SSE-S3, SSE-KMS, bucket keys, and default encryption rules.", true, true, true),
        new("logging", "Server access logging", "Configuration", "Set the target bucket, prefix, and target grants."),
        new("website", "Static website hosting", "Configuration", "Configure index, error, and routing rules.", true, true, true),
        new("requestPayment", "Requester pays", "Configuration", "Choose whether the bucket owner or requester pays request costs."),
        new("acceleration", "Transfer acceleration", "Configuration", "Enable or suspend S3 transfer acceleration."),
        new("objectLock", "Object Lock", "Data protection", "Read default retention and governance/compliance settings. Object Lock cannot be disabled after creation."),
        new("tags", "Bucket tags", "Configuration", "Edit the bucket tag set.", true, true, true),
        new("notifications", "Event notifications", "Configuration", "Configure topic, queue, and Lambda event destinations."),
        new("replication", "Replication", "Data protection", "Configure same-region or cross-region replication rules.", true, true, true),
        new("intelligentTiering", "Intelligent-Tiering", "Automation", "List, read, create, update, or delete Intelligent-Tiering configurations.", true, true, true, true),
        new("inventory", "Inventory", "Automation", "List, read, create, update, or delete inventory reports.", true, true, true, true),
        new("metrics", "Metrics", "Automation", "List, read, create, update, or delete CloudWatch request metrics.", true, true, true, true),
        new("analytics", "Storage analytics", "Automation", "List, read, create, update, or delete storage class analysis exports.", true, true, true, true)
    ];

    private static readonly Dictionary<string, AdvancedHandler> Handlers = new()
    {
        ["location"] = new(typeof(GetBucketLocationRequest),
            async (s, b, _, ct) => await s._client.GetBucketLocationAsync(new GetBucketLocationRequest { BucketName = b }, ct), null, null),
        ["acl"] = new(typeof(PutACLRequest),
            async (s, b, _, ct) => await s._client.GetACLAsync(new GetACLRequest { BucketName = b }, ct),
            async (s, b, _, request, ct) => await s._client.PutACLAsync((PutACLRequest)request, ct), null),
        ["policy"] = new(typeof(PutBucketPolicyRequest),
            async (s, b, _, ct) => await s._client.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = b }, ct),
            async (s, b, _, request, ct) => await s._client.PutBucketPolicyAsync((PutBucketPolicyRequest)request, ct),
            async (s, b, _, ct) => await s._client.DeleteBucketPolicyAsync(b, ct)),
        ["policyStatus"] = new(typeof(GetBucketPolicyStatusRequest),
            async (s, b, _, ct) => await s._client.GetBucketPolicyStatusAsync(new GetBucketPolicyStatusRequest { BucketName = b }, ct), null, null),
        ["publicAccessBlock"] = new(typeof(PutPublicAccessBlockRequest),
            async (s, b, _, ct) => await s._client.GetPublicAccessBlockAsync(new GetPublicAccessBlockRequest { BucketName = b }, ct),
            async (s, b, _, request, ct) => await s._client.PutPublicAccessBlockAsync((PutPublicAccessBlockRequest)request, ct),
            async (s, b, _, ct) => await s._client.DeletePublicAccessBlockAsync(new DeletePublicAccessBlockRequest { BucketName = b }, ct)),
        ["ownership"] = new(typeof(PutBucketOwnershipControlsRequest),
            async (s, b, _, ct) => await s._client.GetBucketOwnershipControlsAsync(new GetBucketOwnershipControlsRequest { BucketName = b }, ct),
            async (s, b, _, request, ct) => await s._client.PutBucketOwnershipControlsAsync((PutBucketOwnershipControlsRequest)request, ct),
            async (s, b, _, ct) => await s._client.DeleteBucketOwnershipControlsAsync(new DeleteBucketOwnershipControlsRequest { BucketName = b }, ct)),
        ["cors"] = new(typeof(PutCORSConfigurationRequest),
            async (s, b, _, ct) => await s._client.GetCORSConfigurationAsync(new GetCORSConfigurationRequest { BucketName = b }, ct),
            async (s, b, _, request, ct) => await s._client.PutCORSConfigurationAsync((PutCORSConfigurationRequest)request, ct),
            async (s, b, _, ct) => await s._client.DeleteCORSConfigurationAsync(new DeleteCORSConfigurationRequest { BucketName = b }, ct)),
        ["lifecycle"] = new(typeof(PutLifecycleConfigurationRequest),
            async (s, b, _, ct) => await s._client.GetLifecycleConfigurationAsync(new GetLifecycleConfigurationRequest { BucketName = b }, ct),
            async (s, b, _, request, ct) => await s._client.PutLifecycleConfigurationAsync((PutLifecycleConfigurationRequest)request, ct),
            async (s, b, _, ct) => await s._client.DeleteLifecycleConfigurationAsync(new DeleteLifecycleConfigurationRequest { BucketName = b }, ct)),
        ["versioning"] = new(typeof(PutBucketVersioningRequest),
            async (s, b, _, ct) => await s._client.GetBucketVersioningAsync(new GetBucketVersioningRequest { BucketName = b }, ct),
            async (s, b, _, request, ct) => await s._client.PutBucketVersioningAsync((PutBucketVersioningRequest)request, ct), null),
        ["encryption"] = new(typeof(PutBucketEncryptionRequest),
            async (s, b, _, ct) => await s._client.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = b }, ct),
            async (s, b, _, request, ct) => await s._client.PutBucketEncryptionAsync((PutBucketEncryptionRequest)request, ct),
            async (s, b, _, ct) => await s._client.DeleteBucketEncryptionAsync(new DeleteBucketEncryptionRequest { BucketName = b }, ct)),
        ["logging"] = new(typeof(PutBucketLoggingRequest),
            async (s, b, _, ct) => await s._client.GetBucketLoggingAsync(new GetBucketLoggingRequest { BucketName = b }, ct),
            async (s, b, _, request, ct) => await s._client.PutBucketLoggingAsync((PutBucketLoggingRequest)request, ct), null),
        ["website"] = new(typeof(PutBucketWebsiteRequest),
            async (s, b, _, ct) => await s._client.GetBucketWebsiteAsync(new GetBucketWebsiteRequest { BucketName = b }, ct),
            async (s, b, _, request, ct) => await s._client.PutBucketWebsiteAsync((PutBucketWebsiteRequest)request, ct),
            async (s, b, _, ct) => await s._client.DeleteBucketWebsiteAsync(new DeleteBucketWebsiteRequest { BucketName = b }, ct)),
        ["requestPayment"] = new(typeof(PutBucketRequestPaymentRequest),
            async (s, b, _, ct) => await s._client.GetBucketRequestPaymentAsync(new GetBucketRequestPaymentRequest { BucketName = b }, ct),
            async (s, b, _, request, ct) => await s._client.PutBucketRequestPaymentAsync((PutBucketRequestPaymentRequest)request, ct), null),
        ["acceleration"] = new(typeof(PutBucketAccelerateConfigurationRequest),
            async (s, b, _, ct) => await s._client.GetBucketAccelerateConfigurationAsync(new GetBucketAccelerateConfigurationRequest { BucketName = b }, ct),
            async (s, b, _, request, ct) => await s._client.PutBucketAccelerateConfigurationAsync((PutBucketAccelerateConfigurationRequest)request, ct), null),
        ["objectLock"] = new(typeof(PutObjectLockConfigurationRequest),
            async (s, b, _, ct) => await s._client.GetObjectLockConfigurationAsync(new GetObjectLockConfigurationRequest { BucketName = b }, ct),
            async (s, b, _, request, ct) => await s._client.PutObjectLockConfigurationAsync((PutObjectLockConfigurationRequest)request, ct), null),
        ["tags"] = new(typeof(PutBucketTaggingRequest),
            async (s, b, _, ct) => await s._client.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = b }, ct),
            async (s, b, _, request, ct) => await s._client.PutBucketTaggingAsync((PutBucketTaggingRequest)request, ct),
            async (s, b, _, ct) => await s._client.DeleteBucketTaggingAsync(new DeleteBucketTaggingRequest { BucketName = b }, ct)),
        ["notifications"] = new(typeof(PutBucketNotificationRequest),
            async (s, b, _, ct) => await s._client.GetBucketNotificationAsync(new GetBucketNotificationRequest { BucketName = b }, ct),
            async (s, b, _, request, ct) => await s._client.PutBucketNotificationAsync((PutBucketNotificationRequest)request, ct), null),
        ["replication"] = new(typeof(PutBucketReplicationRequest),
            async (s, b, _, ct) => await s._client.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = b }, ct),
            async (s, b, _, request, ct) => await s._client.PutBucketReplicationAsync((PutBucketReplicationRequest)request, ct),
            async (s, b, _, ct) => await s._client.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = b }, ct)),
        ["intelligentTiering"] = new(typeof(PutBucketIntelligentTieringConfigurationRequest),
            async (s, b, id, ct) => string.IsNullOrWhiteSpace(id)
                ? await s._client.ListBucketIntelligentTieringConfigurationsAsync(new ListBucketIntelligentTieringConfigurationsRequest { BucketName = b }, ct)
                : await s._client.GetBucketIntelligentTieringConfigurationAsync(new GetBucketIntelligentTieringConfigurationRequest { BucketName = b, IntelligentTieringId = id }, ct),
            async (s, b, _, request, ct) => await s._client.PutBucketIntelligentTieringConfigurationAsync((PutBucketIntelligentTieringConfigurationRequest)request, ct),
            async (s, b, id, ct) => await s._client.DeleteBucketIntelligentTieringConfigurationAsync(new DeleteBucketIntelligentTieringConfigurationRequest { BucketName = b, IntelligentTieringId = RequireId(id) }, ct)),
        ["inventory"] = new(typeof(PutBucketInventoryConfigurationRequest),
            async (s, b, id, ct) => string.IsNullOrWhiteSpace(id)
                ? await s._client.ListBucketInventoryConfigurationsAsync(new ListBucketInventoryConfigurationsRequest { BucketName = b }, ct)
                : await s._client.GetBucketInventoryConfigurationAsync(new GetBucketInventoryConfigurationRequest { BucketName = b, InventoryId = id }, ct),
            async (s, b, _, request, ct) => await s._client.PutBucketInventoryConfigurationAsync((PutBucketInventoryConfigurationRequest)request, ct),
            async (s, b, id, ct) => await s._client.DeleteBucketInventoryConfigurationAsync(new DeleteBucketInventoryConfigurationRequest { BucketName = b, InventoryId = RequireId(id) }, ct)),
        ["metrics"] = new(typeof(PutBucketMetricsConfigurationRequest),
            async (s, b, id, ct) => string.IsNullOrWhiteSpace(id)
                ? await s._client.ListBucketMetricsConfigurationsAsync(new ListBucketMetricsConfigurationsRequest { BucketName = b }, ct)
                : await s._client.GetBucketMetricsConfigurationAsync(new GetBucketMetricsConfigurationRequest { BucketName = b, MetricsId = id }, ct),
            async (s, b, _, request, ct) => await s._client.PutBucketMetricsConfigurationAsync((PutBucketMetricsConfigurationRequest)request, ct),
            async (s, b, id, ct) => await s._client.DeleteBucketMetricsConfigurationAsync(new DeleteBucketMetricsConfigurationRequest { BucketName = b, MetricsId = RequireId(id) }, ct)),
        ["analytics"] = new(typeof(PutBucketAnalyticsConfigurationRequest),
            async (s, b, id, ct) => string.IsNullOrWhiteSpace(id)
                ? await s._client.ListBucketAnalyticsConfigurationsAsync(new ListBucketAnalyticsConfigurationsRequest { BucketName = b }, ct)
                : await s._client.GetBucketAnalyticsConfigurationAsync(new GetBucketAnalyticsConfigurationRequest { BucketName = b, AnalyticsId = id }, ct),
            async (s, b, _, request, ct) => await s._client.PutBucketAnalyticsConfigurationAsync((PutBucketAnalyticsConfigurationRequest)request, ct),
            async (s, b, id, ct) => await s._client.DeleteBucketAnalyticsConfigurationAsync(new DeleteBucketAnalyticsConfigurationRequest { BucketName = b, AnalyticsId = RequireId(id) }, ct))
    };

    public static IReadOnlyList<AdvancedOperationDescriptor> GetAdvancedOperations() =>
        OperationList.Select(operation => operation with
        {
            Title = Localization.Get($"Advanced.{operation.Id}.Title"),
            Group = Localization.Get($"Advanced.Group.{operation.Group.Replace(" ", "")}"),
            Description = Localization.Get($"Advanced.{operation.Id}.Description")
        }).ToList();

    public async Task<AdvancedDocument> LoadAdvancedAsync(string operation, string bucket, string configurationId = "", CancellationToken ct = default)
    {
        var handler = Handler(operation);
        object? response = null;
        try
        {
            response = await handler.Read(this, bucket, configurationId, ct);
        }
        catch (AmazonS3Exception error) when (IsMissingConfiguration(error))
        {
        }
        var request = BuildRequest(handler.RequestType, response, bucket, configurationId, operation);
        return new AdvancedDocument(
            response is null ? Localization.Get("Advanced.NoConfiguration") : JsonConvert.SerializeObject(response, AdvancedJson),
            JsonConvert.SerializeObject(request, AdvancedJson),
            response is not null);
    }

    public async Task SaveAdvancedAsync(string operation, string bucket, string configurationId, string requestJson, CancellationToken ct = default)
    {
        var handler = Handler(operation);
        if (handler.Write is null) throw new InvalidOperationException(Localization.Format("Validation.AdvancedReadOnly", operation));
        var request = DeserializeAdvancedRequest(operation, requestJson);
        SetIdentity(request, bucket, configurationId);
        await handler.Write(this, bucket, configurationId, request, ct);
    }

    internal static object DeserializeAdvancedRequest(string operation, string requestJson)
    {
        var handler = Handler(operation);
        if (string.IsNullOrWhiteSpace(requestJson)) throw new ArgumentException(Localization.Get("Validation.JsonRequestRequired"), nameof(requestJson));
        return JsonConvert.DeserializeObject(requestJson, handler.RequestType, AdvancedJson)
            ?? throw new ArgumentException(Localization.Get("Validation.JsonRequestEmpty"), nameof(requestJson));
    }

    public async Task DeleteAdvancedAsync(string operation, string bucket, string configurationId = "", CancellationToken ct = default)
    {
        var handler = Handler(operation);
        if (handler.Delete is null) throw new InvalidOperationException(Localization.Format("Validation.AdvancedCannotDelete", operation));
        await handler.Delete(this, bucket, configurationId, ct);
    }

    public async Task<string> GetObjectAclJsonAsync(string bucket, string key, CancellationToken ct = default)
    {
        var response = await _client.GetACLAsync(new GetACLRequest { BucketName = bucket, Key = key }, ct);
        return JsonConvert.SerializeObject(response, AdvancedJson);
    }

    public async Task PutObjectAclJsonAsync(string bucket, string key, string json, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(json) || JToken.Parse(json) is not JObject document)
            throw new ArgumentException(Localization.Get("Validation.JsonAclRequired"), nameof(json));
        foreach (var member in ObjectAclResponseOnlyMembers)
            document.Property(member, StringComparison.OrdinalIgnoreCase)?.Remove();
        var request = document.ToObject<PutACLRequest>(JsonSerializer.Create(AdvancedJson))
            ?? throw new ArgumentException(Localization.Get("Validation.JsonAclRequired"), nameof(json));
        request.BucketName = bucket;
        request.Key = key;
        await _client.PutACLAsync(request, ct);
    }

    private static AdvancedHandler Handler(string operation) =>
        Handlers.TryGetValue(operation, out var handler)
            ? handler
            : throw new ArgumentOutOfRangeException(nameof(operation), operation, Localization.Get("Validation.UnknownAdvancedOperation"));

    private static object BuildRequest(Type type, object? response, string bucket, string configurationId, string operation)
    {
        // Operations whose Get* response and Put* request use different property names need an
        // explicit mapping; otherwise the editable template is empty and saving it would erase
        // the current configuration (for example, disabling access logging).
        object request = operation switch
        {
            "policy" => new PutBucketPolicyRequest { Policy = (response as GetBucketPolicyResponse)?.Policy ?? "" },
            "logging" => new PutBucketLoggingRequest
            {
                LoggingConfig = (response as GetBucketLoggingResponse)?.BucketLoggingConfig ?? new S3BucketLoggingConfig()
            },
            "requestPayment" => new PutBucketRequestPaymentRequest
            {
                RequestPaymentConfiguration = new RequestPaymentConfiguration
                {
                    Payer = (response as GetBucketRequestPaymentResponse)?.Payer ?? "BucketOwner"
                }
            },
            "acceleration" => new PutBucketAccelerateConfigurationRequest
            {
                AccelerateConfiguration = new AccelerateConfiguration
                {
                    Status = (response as GetBucketAccelerateConfigurationResponse)?.Status ?? BucketAccelerateStatus.Suspended
                }
            },
            _ => CreateRequest(type, response)
        };
        SetIdentity(request, bucket, configurationId);
        return request;
    }

    private static object CreateRequest(Type type, object? response)
    {
        var request = Activator.CreateInstance(type) ?? throw new InvalidOperationException(Localization.Format("Validation.CannotCreateRequest", type.Name));
        if (response is not null) CopyMatchingProperties(response, request);
        return request;
    }

    private static void CopyMatchingProperties(object source, object destination)
    {
        var sourceProperties = source.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.CanRead).ToDictionary(property => property.Name, StringComparer.Ordinal);
        foreach (var target in destination.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!target.CanWrite || target.GetIndexParameters().Length > 0 || !sourceProperties.TryGetValue(target.Name, out var sourceProperty))
                continue;
            var value = sourceProperty.GetValue(source);
            if (value is null || !target.PropertyType.IsInstanceOfType(value)) continue;
            target.SetValue(destination, value);
        }
    }

    private static void SetIdentity(object request, string bucket, string configurationId)
    {
        var type = request.GetType();
        type.GetProperty("BucketName")?.SetValue(request, bucket);
        if (string.IsNullOrWhiteSpace(configurationId)) return;
        foreach (var propertyName in new[] { "Id", "IntelligentTieringId", "InventoryId", "MetricsId", "AnalyticsId" })
        {
            var id = type.GetProperty(propertyName);
            if (id?.CanWrite == true && id.PropertyType == typeof(string)) id.SetValue(request, configurationId);
        }
        foreach (var propertyName in new[] { "Configuration", "IntelligentTieringConfiguration", "InventoryConfiguration", "MetricsConfiguration", "AnalyticsConfiguration" })
        {
            var configuration = type.GetProperty(propertyName)?.GetValue(request);
            if (configuration is null) continue;
            foreach (var idProperty in new[] { "Id", "IntelligentTieringId", "InventoryId", "MetricsId", "AnalyticsId" })
                configuration.GetType().GetProperty(idProperty)?.SetValue(configuration, configurationId);
        }
    }

    // A deleted or mistyped bucket is also a 404, but it must surface as an error rather than as
    // "no configuration" with an editable template.
    private static bool IsMissingConfiguration(AmazonS3Exception error) =>
        error.ErrorCode != "NoSuchBucket" && error.StatusCode == HttpStatusCode.NotFound ||
        error.ErrorCode is "NoSuchBucketPolicy" or "NoSuchCORSConfiguration" or "NoSuchWebsiteConfiguration" or
            "NoSuchLifecycleConfiguration" or "NoSuchTagSet" or "NoSuchConfiguration" or
            "ObjectLockConfigurationNotFoundError" or "ReplicationConfigurationNotFoundError" or
            "OwnershipControlsNotFoundError" or "ServerSideEncryptionConfigurationNotFoundError" or
            "NoSuchPublicAccessBlockConfiguration";

    private static string RequireId(string value) =>
        string.IsNullOrWhiteSpace(value) ? throw new ArgumentException(Localization.Get("Validation.ConfigurationIdRequired")) : value;
}
