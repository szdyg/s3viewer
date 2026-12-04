using Amazon.S3;
using Amazon.S3.Model;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Moq;
using Newtonsoft.Json.Linq;
using S3Viewer.Models;
using S3Viewer.Services;
using S3Viewer.ViewModels;
using S3Viewer.Views;
using Xunit;

namespace S3Viewer.Tests;

public sealed class BucketConfigurationTests
{
    [AvaloniaFact]
    public void EveryWritableConfigurationBuildsStrictSdkRequest()
    {
        foreach (var operation in S3Service.GetAdvancedOperations().Where(operation => operation.CanWrite))
        {
            var form = new ConfigurationForm(ConfigurationFormFactory.Create(operation.Id), "{}");
            Populate(form.Fields);
            foreach (var group in form.Groups)
            {
                var item = group.AddItem();
                Populate(item.Fields);
            }

            var json = form.BuildRequestJson();
            var request = S3Service.DeserializeAdvancedRequest(operation.Id, json);

            Assert.NotNull(request);
        }
    }

    [AvaloniaFact]
    public void PolicyEditorPreservesUnexposedStatementFields()
    {
        var policy = new JObject(
            new JProperty("Version", "2012-10-17"),
            new JProperty("Statement", new JArray(new JObject(
                new JProperty("Sid", "ReadOnly"),
                new JProperty("Effect", "Allow"),
                new JProperty("Principal", new JObject(new JProperty("AWS", "arn:aws:iam::123456789012:user/reader"))),
                new JProperty("Action", new JArray("s3:GetObject")),
                new JProperty("Resource", "arn:aws:s3:::example-bucket/*"),
                new JProperty("Condition", new JObject(new JProperty("Bool", new JObject(new JProperty("aws:SecureTransport", "true")))))))));
        var request = new JObject(new JProperty("BucketName", "example-bucket"), new JProperty("Policy", policy.ToString())).ToString();
        var form = new ConfigurationForm(ConfigurationFormFactory.Create("policy"), request);

        form.Groups[0].Items[0].Fields.Single(field => field.Schema.Path == "Principal").Value = "*";
        var saved = JObject.Parse(form.BuildRequestJson());
        var statement = JObject.Parse(saved["Policy"]!.Value<string>()!)["Statement"]!.Single();

        Assert.Equal("*", statement["Principal"]);
        Assert.Equal("true", statement["Condition"]!["Bool"]!["aws:SecureTransport"]);
        Assert.Equal("example-bucket", saved["BucketName"]);
    }

    [AvaloniaFact]
    public void DisabledLoggingDoesNotRecreateConfigurationFromChildFields()
    {
        const string request = """
        {
          "BucketName": "source-bucket",
          "LoggingConfig": { "TargetBucketName": "log-bucket", "TargetPrefix": "logs/" }
        }
        """;
        var form = new ConfigurationForm(ConfigurationFormFactory.Create("logging"), request);
        form.Fields.Single(field => field.Schema.Kind == ConfigurationFieldKind.ObjectBoolean).IsChecked = false;

        var saved = JObject.Parse(form.BuildRequestJson());

        Assert.Null(saved["LoggingConfig"]);
    }

    [AvaloniaFact]
    public void MfaDeleteRequiresCredentialsAndMapsAuthenticationValue()
    {
        var form = new ConfigurationForm(ConfigurationFormFactory.Create("versioning"), "{}");
        form.Fields.Single(field => field.Schema.Path == "VersioningConfig.EnableMfaDelete").IsChecked = true;

        Assert.Throws<FormatException>(() => form.BuildRequestJson());

        form.Fields.Single(field => field.Schema.Path == "MfaCodes.SerialNumber").Value = "arn:aws:iam::123456789012:mfa/admin";
        form.Fields.Single(field => field.Schema.Path == "MfaCodes.AuthenticationValue").Value = "123456";
        var request = Assert.IsType<PutBucketVersioningRequest>(S3Service.DeserializeAdvancedRequest("versioning", form.BuildRequestJson()));

        Assert.Equal("123456", request.MfaCodes.AuthenticationValue);
        Assert.True(request.VersioningConfig.EnableMfaDelete);
    }

    [AvaloniaFact]
    public void AllFormResourcesAreLocalized()
    {
        try
        {
            foreach (var language in new[] { Localization.English, Localization.Chinese })
            {
                Localization.SetLanguage(language);
                foreach (var operation in S3Service.GetAdvancedOperations())
                {
                    var schema = ConfigurationFormFactory.Create(operation.Id);
                    var fields = schema.Fields.Concat(schema.Groups.SelectMany(group => group.Fields));
                    foreach (var field in fields)
                    {
                        Assert.False(field.Label.StartsWith("Form.", StringComparison.Ordinal), field.Label);
                        Assert.All(field.Options ?? [], option => Assert.False(option.Label.StartsWith("Form.Option.", StringComparison.Ordinal), option.Label));
                    }
                }
            }
        }
        finally
        {
            Localization.SetLanguage(Localization.English);
        }
    }

    [AvaloniaFact]
    public async Task BucketConfigurationDialogRendersGuidedForm()
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetBucketVersioningAsync(It.IsAny<GetBucketVersioningRequest>(), default))
            .ReturnsAsync(new GetBucketVersioningResponse
            {
                VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled, EnableMfaDelete = false }
            });
        using var service = new S3Service(client.Object);
        var model = new BucketConfigurationViewModel(service, "example-bucket");
        var window = new BucketConfigurationDialog { DataContext = model };
        try
        {
            window.Show();
            for (var attempt = 0; attempt < 100 && model.Editor?.Fields[0].Value != "Enabled"; attempt++)
            {
                Dispatcher.UIThread.RunJobs();
                await Task.Delay(10);
            }
            Dispatcher.UIThread.RunJobs();

            Assert.NotNull(window.FindControl<ItemsControl>("GuidedFields"));
            Assert.NotNull(window.FindControl<ItemsControl>("GuidedGroups"));
            Assert.Equal("Enabled", model.Editor!.Fields[0].Value);
            Assert.Equal(4, model.Editor.Fields.Count);
            Assert.False(model.Editor.Fields[2].IsEnabled);
            model.Editor.Fields[1].IsChecked = true;
            Assert.True(model.Editor.Fields[2].IsEnabled);
            model.Editor.Fields[1].IsChecked = false;

            if (Environment.GetEnvironmentVariable("S3VIEWER_CONFIGURATION_SCREENSHOT") is { Length: > 0 } path)
            {
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                frame.Save(path);
                Assert.True(File.Exists(path));
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ObjectAclSaveAcceptsLoadedResponseJson()
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetACLAsync(It.IsAny<GetACLRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetACLResponse
            {
                HttpStatusCode = System.Net.HttpStatusCode.OK,
                ContentLength = 42,
                AccessControlList = new S3AccessControlList
                {
                    Owner = new Owner { Id = "owner" },
                    Grants = [new S3Grant { Grantee = new S3Grantee { CanonicalUser = "owner" }, Permission = S3Permission.FULL_CONTROL }]
                }
            });
        PutACLRequest? sent = null;
        client.Setup(c => c.PutACLAsync(It.IsAny<PutACLRequest>(), It.IsAny<CancellationToken>()))
            .Callback<PutACLRequest, CancellationToken>((request, _) => sent = request)
            .ReturnsAsync(new PutACLResponse());
        using var service = new S3Service(client.Object);

        var json = await service.GetObjectAclJsonAsync("bucket", "key.txt");
        await service.PutObjectAclJsonAsync("bucket", "key.txt", json);

        Assert.NotNull(sent);
        Assert.Equal("key.txt", sent.Key);
        Assert.Equal(S3Permission.FULL_CONTROL, Assert.Single(sent.AccessControlList.Grants).Permission);
    }

    [AvaloniaFact]
    public void BlankOptionalFieldsDoNotCreateEmptyParentObjects()
    {
        var lifecycle = new ConfigurationForm(ConfigurationFormFactory.Create("lifecycle"), "{}");
        var rule = lifecycle.Groups[0].AddItem();
        rule.Fields.Single(field => field.Schema.Path == "Id").Value = "expire";
        rule.Fields.Single(field => field.Schema.Path == "Expiration.Days").Value = "30";
        var savedRule = (JObject)JObject.Parse(lifecycle.BuildRequestJson())["Configuration"]!["Rules"]!.Single();
        Assert.Null(savedRule["Transitions"]);
        Assert.Null(savedRule["NoncurrentVersionExpiration"]);
        Assert.Null(savedRule["AbortIncompleteMultipartUpload"]);
        Assert.Equal(30, savedRule["Expiration"]!["Days"]!.Value<int>());
        Assert.IsType<PutLifecycleConfigurationRequest>(S3Service.DeserializeAdvancedRequest("lifecycle", lifecycle.BuildRequestJson()));

        var metrics = new ConfigurationForm(ConfigurationFormFactory.Create("metrics"), "{}");
        metrics.Fields.Single(field => field.Schema.Path == "MetricsConfiguration.MetricsId").Value = "all";
        var metricsJson = metrics.BuildRequestJson();
        Assert.Null(JObject.Parse(metricsJson)["MetricsConfiguration"]!["MetricsFilter"]);
        Assert.IsType<PutBucketMetricsConfigurationRequest>(S3Service.DeserializeAdvancedRequest("metrics", metricsJson));

        var versioning = new ConfigurationForm(ConfigurationFormFactory.Create("versioning"),
            """{ "VersioningConfig": { "Status": "Enabled" }, "MfaCodes": {} }""");
        Assert.Null(JObject.Parse(versioning.BuildRequestJson())["MfaCodes"]);

        var website = new ConfigurationForm(ConfigurationFormFactory.Create("website"), "{}");
        website.Fields.Single(field => field.Schema.Kind == ConfigurationFieldKind.ObjectBoolean).IsChecked = true;
        var websiteConfiguration = JObject.Parse(website.BuildRequestJson())["WebsiteConfiguration"]!;
        Assert.Null(websiteConfiguration["RedirectAllRequestsTo"]);
        Assert.Equal("index.html", websiteConfiguration["IndexDocumentSuffix"]!.Value<string>());
    }

    [AvaloniaFact]
    public void PolicyEditorPreservesNonAwsPrincipals()
    {
        var policy = new JObject(
            new JProperty("Version", "2012-10-17"),
            new JProperty("Statement", new JArray(new JObject(
                new JProperty("Effect", "Allow"),
                new JProperty("Principal", new JObject(
                    new JProperty("Service", "logging.s3.amazonaws.com"),
                    new JProperty("AWS", "arn:aws:iam::123456789012:root"))),
                new JProperty("Action", "s3:PutObject"),
                new JProperty("Resource", "arn:aws:s3:::example-bucket/*")))));
        var request = new JObject(new JProperty("Policy", policy.ToString())).ToString();
        var form = new ConfigurationForm(ConfigurationFormFactory.Create("policy"), request);
        var principal = form.Groups[0].Items[0].Fields.Single(field => field.Schema.Path == "Principal");

        var unchanged = JObject.Parse(JObject.Parse(form.BuildRequestJson())["Policy"]!.Value<string>()!)["Statement"]!.Single()["Principal"]!;
        Assert.True(JToken.DeepEquals(policy["Statement"]![0]!["Principal"], unchanged));

        principal.Value = "Service:logging.s3.amazonaws.com\narn:aws:iam::123456789012:root\narn:aws:iam::210987654321:root";
        var edited = JObject.Parse(JObject.Parse(form.BuildRequestJson())["Policy"]!.Value<string>()!)["Statement"]!.Single()["Principal"]!;
        Assert.Equal("logging.s3.amazonaws.com", edited["Service"]!.Value<string>());
        Assert.Equal(["arn:aws:iam::123456789012:root", "arn:aws:iam::210987654321:root"], edited["AWS"]!.Values<string>());
    }

    [AvaloniaFact]
    public async Task FailedLoadKeepsSaveDisabled()
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetPublicAccessBlockAsync(It.IsAny<GetPublicAccessBlockRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonS3Exception("denied") { StatusCode = System.Net.HttpStatusCode.Forbidden, ErrorCode = "AccessDenied" });
        using var service = new S3Service(client.Object);
        var model = new BucketConfigurationViewModel(service, "example-bucket");
        model.SelectedOperation = model.Operations.Single(operation => operation.Id == "publicAccessBlock");
        Assert.False(model.CanSave);

        await model.LoadAsync();
        await model.SaveAsync();

        Assert.NotEmpty(model.Error);
        Assert.False(model.CanSave);
        client.Verify(c => c.PutPublicAccessBlockAsync(It.IsAny<PutPublicAccessBlockRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [AvaloniaFact]
    public async Task SelectionChangedDuringLoadShowsLatestOperation()
    {
        var lifecycle = new TaskCompletionSource<GetLifecycleConfigurationResponse>();
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetLifecycleConfigurationAsync(It.IsAny<GetLifecycleConfigurationRequest>(), It.IsAny<CancellationToken>()))
            .Returns(lifecycle.Task);
        client.Setup(c => c.GetCORSConfigurationAsync(It.IsAny<GetCORSConfigurationRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetCORSConfigurationResponse
            {
                Configuration = new CORSConfiguration { Rules = [new CORSRule { AllowedOrigins = ["*"], AllowedMethods = ["GET"] }] }
            });
        using var service = new S3Service(client.Object);
        var model = new BucketConfigurationViewModel(service, "example-bucket");
        var cors = model.Operations.Single(operation => operation.Id == "cors");

        model.SelectedOperation = model.Operations.Single(operation => operation.Id == "lifecycle");
        var load = model.LoadAsync();
        model.SelectedOperation = cors;
        await model.LoadAsync(); // dropped by the busy guard, like the dialog's selection handler
        lifecycle.SetResult(new GetLifecycleConfigurationResponse { Configuration = new LifecycleConfiguration { Rules = [] } });
        await load;

        Assert.Same(cors, model.SelectedOperation);
        Assert.Contains(model.Editor!.Groups[0].Schema.Fields, field => field.Path == "AllowedOrigins");
        Assert.Equal("*", model.Editor.Groups[0].Items.Single().Fields.Single(field => field.Schema.Path == "AllowedOrigins").Value);
        Assert.True(model.CanSave);
    }

    [AvaloniaFact]
    public async Task ConfigurationIdChangeDisablesSaveUntilReloaded()
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetBucketMetricsConfigurationAsync(It.IsAny<GetBucketMetricsConfigurationRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((GetBucketMetricsConfigurationRequest request, CancellationToken _) => MetricsResponse(request.MetricsId));
        PutBucketMetricsConfigurationRequest? sent = null;
        client.Setup(c => c.PutBucketMetricsConfigurationAsync(It.IsAny<PutBucketMetricsConfigurationRequest>(), It.IsAny<CancellationToken>()))
            .Callback<PutBucketMetricsConfigurationRequest, CancellationToken>((request, _) => sent = request)
            .ReturnsAsync(new PutBucketMetricsConfigurationResponse());
        using var service = new S3Service(client.Object);
        var model = new BucketConfigurationViewModel(service, "example-bucket");
        model.SelectedOperation = model.Operations.Single(operation => operation.Id == "metrics");
        model.ConfigurationId = "A";
        await model.LoadAsync();
        Assert.True(model.CanSave);

        model.ConfigurationId = "B";
        Assert.False(model.CanSave);
        await model.SaveAsync();
        client.Verify(c => c.PutBucketMetricsConfigurationAsync(It.IsAny<PutBucketMetricsConfigurationRequest>(), It.IsAny<CancellationToken>()), Times.Never);

        model.ConfigurationId = "A";
        Assert.True(model.CanSave);
        model.ConfigurationId = "B";
        await model.LoadAsync();
        Assert.True(model.CanSave);
        await model.SaveAsync();

        Assert.NotNull(sent);
        Assert.Equal("B", sent.MetricsId);
        Assert.Equal("b/", ((MetricsPrefixPredicate)sent.MetricsConfiguration.MetricsFilter.MetricsFilterPredicate).Prefix);
    }

    [AvaloniaFact]
    public async Task ConfigurationIdChangedDuringLoadLoadsLatestId()
    {
        var first = new TaskCompletionSource<GetBucketMetricsConfigurationResponse>();
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetBucketMetricsConfigurationAsync(It.Is<GetBucketMetricsConfigurationRequest>(r => r.MetricsId == "A"), It.IsAny<CancellationToken>()))
            .Returns(first.Task);
        client.Setup(c => c.GetBucketMetricsConfigurationAsync(It.Is<GetBucketMetricsConfigurationRequest>(r => r.MetricsId == "B"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MetricsResponse("B"));
        using var service = new S3Service(client.Object);
        var model = new BucketConfigurationViewModel(service, "example-bucket");
        model.SelectedOperation = model.Operations.Single(operation => operation.Id == "metrics");
        model.ConfigurationId = "A";

        var load = model.LoadAsync();
        model.ConfigurationId = "B";
        first.SetResult(MetricsResponse("A"));
        await load;

        Assert.True(model.CanSave);
        Assert.Equal("b/", model.Editor!.Fields.Single(field => field.Schema.Path.EndsWith(".Prefix", StringComparison.Ordinal)).Value);
    }

    [AvaloniaFact]
    public async Task AbandonedLoadFailureDoesNotBlockCurrentOperation()
    {
        var lifecycle = new TaskCompletionSource<GetLifecycleConfigurationResponse>();
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetLifecycleConfigurationAsync(It.IsAny<GetLifecycleConfigurationRequest>(), It.IsAny<CancellationToken>()))
            .Returns(lifecycle.Task);
        client.Setup(c => c.GetCORSConfigurationAsync(It.IsAny<GetCORSConfigurationRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetCORSConfigurationResponse
            {
                Configuration = new CORSConfiguration { Rules = [new CORSRule { AllowedOrigins = ["*"], AllowedMethods = ["GET"] }] }
            });
        using var service = new S3Service(client.Object);
        var model = new BucketConfigurationViewModel(service, "example-bucket");
        var cors = model.Operations.Single(operation => operation.Id == "cors");

        model.SelectedOperation = model.Operations.Single(operation => operation.Id == "lifecycle");
        var load = model.LoadAsync();
        model.SelectedOperation = cors;
        lifecycle.SetException(new AmazonS3Exception("denied") { StatusCode = System.Net.HttpStatusCode.Forbidden, ErrorCode = "AccessDenied" });
        await load;

        Assert.Equal("", model.Error);
        Assert.True(model.CanSave);
        Assert.Equal("*", model.Editor!.Groups[0].Items.Single().Fields.Single(field => field.Schema.Path == "AllowedOrigins").Value);
    }

    [AvaloniaTheory]
    [InlineData("Grant")]
    [InlineData("Permision")]
    [InlineData("AccessControlLst")]
    public async Task ObjectAclSaveRejectsMisspelledMembers(string misspelling)
    {
        var client = new Mock<IAmazonS3>();
        using var service = new S3Service(client.Object);
        var json = """
            {
              "HttpStatusCode": "OK",
              "ResponseMetadata": { "RequestId": "1" },
              "AccessControlList": {
                "Owner": { "Id": "owner" },
                "Grants": [ { "Grantee": { "CanonicalUser": "owner" }, "Permission": "FULL_CONTROL" } ]
              }
            }
            """;
        var original = misspelling switch
        {
            "Grant" => "\"Grants\"",
            "Permision" => "\"Permission\"",
            _ => "\"AccessControlList\""
        };
        json = json.Replace(original, $"\"{misspelling}\"");

        await Assert.ThrowsAnyAsync<Newtonsoft.Json.JsonException>(() => service.PutObjectAclJsonAsync("bucket", "key.txt", json));
        client.Verify(c => c.PutACLAsync(It.IsAny<PutACLRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static GetBucketMetricsConfigurationResponse MetricsResponse(string id) => new()
    {
        MetricsConfiguration = new MetricsConfiguration
        {
            MetricsId = id,
            MetricsFilter = new MetricsFilter { MetricsFilterPredicate = new MetricsPrefixPredicate(id.ToLowerInvariant() + "/") }
        }
    };

    [AvaloniaFact]
    public async Task UncheckingEnableToggleMarksSaveAsDelete()
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetBucketWebsiteAsync(It.IsAny<GetBucketWebsiteRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetBucketWebsiteResponse { WebsiteConfiguration = new WebsiteConfiguration { IndexDocumentSuffix = "index.html" } });
        using var service = new S3Service(client.Object);
        var model = new BucketConfigurationViewModel(service, "example-bucket");
        model.SelectedOperation = model.Operations.Single(operation => operation.Id == "website");
        await model.LoadAsync();
        Assert.False(model.SaveWillDelete);

        model.Editor!.Fields.Single(field => field.Schema.Kind == ConfigurationFieldKind.ObjectBoolean).IsChecked = false;

        Assert.True(model.SaveWillDelete);
    }

    [AvaloniaFact]
    public async Task ReadOnlyOperationWithoutConfigurationLoadsEmptyForm()
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetBucketPolicyStatusAsync(It.IsAny<GetBucketPolicyStatusRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonS3Exception("none") { StatusCode = System.Net.HttpStatusCode.NotFound, ErrorCode = "NoSuchBucketPolicy" });
        using var service = new S3Service(client.Object);
        var model = new BucketConfigurationViewModel(service, "example-bucket");
        model.SelectedOperation = model.Operations.Single(operation => operation.Id == "policyStatus");

        await model.LoadAsync();

        Assert.Equal("", model.Error);
        Assert.False(model.Editor!.Fields.Single().IsChecked);
    }

    [AvaloniaTheory]
    [InlineData("eu-west-1", "eu-west-1")]
    [InlineData("", "us-east-1")]
    public async Task LocationFormShowsBucketRegion(string location, string expected)
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetBucketLocationAsync(It.IsAny<GetBucketLocationRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetBucketLocationResponse { Location = new S3Region(location) });
        using var service = new S3Service(client.Object);
        var model = new BucketConfigurationViewModel(service, "example-bucket");
        model.SelectedOperation = model.Operations.Single(operation => operation.Id == "location");

        await model.LoadAsync();

        Assert.Equal(expected, model.Editor!.Fields.Single().Value);
    }

    [AvaloniaFact]
    public void RemovingItemRenumbersRemainingItems()
    {
        var form = new ConfigurationForm(ConfigurationFormFactory.Create("acl"), "{}");
        var group = form.Groups[0];
        var first = group.AddItem();
        group.AddItem();
        group.AddItem();

        group.RemoveItem(first);
        var added = group.AddItem();

        Assert.Equal([$"{group.Schema.ItemTitle} 1", $"{group.Schema.ItemTitle} 2", $"{group.Schema.ItemTitle} 3"],
            group.Items.Select(item => item.Title));
        Assert.Equal($"{group.Schema.ItemTitle} 3", added.Title);
    }

    private static void Populate(IEnumerable<ConfigurationField> fields)
    {
        foreach (var field in fields)
        {
            if (field.IsBoolean)
            {
                field.IsChecked = true;
                continue;
            }
            if (field.IsChoice && field.Value.Length == 0 && field.Options.FirstOrDefault(option => option.Value.Length > 0) is { } option)
                field.Value = option.Value;
            if (field.Value.Length > 0) continue;
            field.Value = field.Schema.Kind switch
            {
                ConfigurationFieldKind.Integer => Math.Max(1, field.Schema.Minimum).ToString(System.Globalization.CultureInfo.InvariantCulture),
                ConfigurationFieldKind.Principal => "*",
                ConfigurationFieldKind.TextList when field.Schema.Path == "Events" => "s3:ObjectCreated:*",
                ConfigurationFieldKind.TextList when field.Schema.Path == "Action" => "s3:GetObject",
                ConfigurationFieldKind.TextList when field.Schema.Path == "AllowedMethods" => "GET",
                ConfigurationFieldKind.TextList => "Size",
                _ => "sample"
            };
        }
    }
}
