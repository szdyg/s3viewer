using S3Viewer.Models;

namespace S3Viewer.Services;

public static class ConfigurationFormFactory
{
    public static ConfigurationFormSchema Create(string operation) => operation switch
    {
        "location" => new([
            F("Location", "Form.LocationConstraint", DefaultValue: "us-east-1", EmptyUsesDefault: true)
        ], []),
        "acl" => new([
            F("CannedACL", "Form.CannedAcl", "Form.CannedAcl.Hint", ConfigurationFieldKind.Choice,
                Options: Options("", "private", "public-read", "public-read-write", "authenticated-read", "bucket-owner-read", "bucket-owner-full-control", "aws-exec-read", "log-delivery-write"))
        ], [
            G("Form.Grants", "Form.Grants.Hint", "AccessControlList.Grants", "Form.Grant", "Permission", [
                F("Grantee.Type", "Form.GranteeType", Kind: ConfigurationFieldKind.Choice, Required: true,
                    Options: Options("CanonicalUser", "AmazonCustomerByEmail", "Group")),
                F("Grantee.CanonicalUser", "Form.CanonicalUser", RequiredWhenPath: "Grantee.Type", RequiredWhenValue: "CanonicalUser"),
                F("Grantee.EmailAddress", "Form.EmailAddress", RequiredWhenPath: "Grantee.Type", RequiredWhenValue: "AmazonCustomerByEmail"),
                F("Grantee.URI", "Form.GroupUri", RequiredWhenPath: "Grantee.Type", RequiredWhenValue: "Group"),
                F("Grantee.DisplayName", "Form.DisplayName"),
                F("Permission", "Form.Permission", Kind: ConfigurationFieldKind.Choice, Required: true,
                    Options: Options("FULL_CONTROL", "READ", "WRITE", "READ_ACP", "WRITE_ACP"))
            ])
        ]),
        "policy" => new([
            F("Version", "Form.PolicyVersion", DefaultValue: "2012-10-17", Required: true),
            F("Id", "Form.PolicyId")
        ], [
            G("Form.PolicyStatements", "Form.PolicyStatements.Hint", "Statement", "Form.Statement", "Sid", [
                F("Sid", "Form.StatementId"),
                F("Effect", "Form.Effect", Kind: ConfigurationFieldKind.Choice, Required: true, DefaultValue: "Allow", Options: Options("Allow", "Deny")),
                F("Principal", "Form.Principal", "Form.Principal.Hint", ConfigurationFieldKind.Principal, true),
                F("Action", "Form.Actions", "Form.OnePerLine", ConfigurationFieldKind.TextList, true),
                F("Resource", "Form.Resources", "Form.Resources.Hint", ConfigurationFieldKind.TextList, true)
            ], 1)
        ], EmbeddedPolicy: true),
        "policyStatus" => new([
            F("PolicyStatus.IsPublic", "Form.PolicyIsPublic", Kind: ConfigurationFieldKind.Boolean)
        ], []),
        "publicAccessBlock" => new([
            F("PublicAccessBlockConfiguration.BlockPublicAcls", "Form.BlockPublicAcls", "Form.BlockPublicAcls.Hint", ConfigurationFieldKind.Boolean),
            F("PublicAccessBlockConfiguration.IgnorePublicAcls", "Form.IgnorePublicAcls", "Form.IgnorePublicAcls.Hint", ConfigurationFieldKind.Boolean),
            F("PublicAccessBlockConfiguration.BlockPublicPolicy", "Form.BlockPublicPolicy", "Form.BlockPublicPolicy.Hint", ConfigurationFieldKind.Boolean),
            F("PublicAccessBlockConfiguration.RestrictPublicBuckets", "Form.RestrictPublicBuckets", "Form.RestrictPublicBuckets.Hint", ConfigurationFieldKind.Boolean)
        ], []),
        "ownership" => new([
            F("OwnershipControls.Rules[0].ObjectOwnership", "Form.ObjectOwnership", "Form.ObjectOwnership.Hint", ConfigurationFieldKind.Choice,
                Required: true, DefaultValue: "BucketOwnerEnforced", Options: Options("ObjectWriter", "BucketOwnerPreferred", "BucketOwnerEnforced"))
        ], []),
        "cors" => new([], [
            G("Form.CorsRules", "Form.CorsRules.Hint", "Configuration.Rules", "Form.CorsRule", "ID", [
                F("ID", "Form.RuleId"),
                F("AllowedOrigins", "Form.AllowedOrigins", "Form.OnePerLine", ConfigurationFieldKind.TextList, true),
                F("AllowedMethods", "Form.AllowedMethods", "Form.AllowedMethods.Hint", ConfigurationFieldKind.TextList, true),
                F("AllowedHeaders", "Form.AllowedHeaders", "Form.OnePerLine", ConfigurationFieldKind.TextList),
                F("ExposeHeaders", "Form.ExposeHeaders", "Form.OnePerLine", ConfigurationFieldKind.TextList),
                F("MaxAgeSeconds", "Form.MaxAgeSeconds", Kind: ConfigurationFieldKind.Integer)
            ], 1)
        ]),
        "lifecycle" => new([], [
            G("Form.LifecycleRules", "Form.LifecycleRules.Hint", "Configuration.Rules", "Form.LifecycleRule", "Id", [
                F("Id", "Form.RuleId", Required: true),
                F("Prefix", "Form.Prefix", "Form.Prefix.Hint"),
                F("Status", "Form.Status", Kind: ConfigurationFieldKind.Choice, Required: true, DefaultValue: "Enabled", Options: Options("Enabled", "Disabled")),
                F("Expiration.Days", "Form.ExpirationDays", Kind: ConfigurationFieldKind.Integer, Minimum: 1),
                F("Transitions[0].Days", "Form.TransitionDays", Kind: ConfigurationFieldKind.Integer, Minimum: 1),
                F("Transitions[0].StorageClass", "Form.TransitionStorageClass", Kind: ConfigurationFieldKind.Choice,
                    Options: Options("GLACIER", "STANDARD_IA", "ONEZONE_IA", "INTELLIGENT_TIERING", "DEEP_ARCHIVE", "GLACIER_IR")),
                F("NoncurrentVersionExpiration.NoncurrentDays", "Form.NoncurrentExpirationDays", Kind: ConfigurationFieldKind.Integer, Minimum: 1),
                F("AbortIncompleteMultipartUpload.DaysAfterInitiation", "Form.AbortMultipartDays", Kind: ConfigurationFieldKind.Integer, Minimum: 1)
            ], 1)
        ]),
        "versioning" => new([
            F("VersioningConfig.Status", "Form.VersioningStatus", "Form.VersioningStatus.Hint", ConfigurationFieldKind.Choice,
                Required: true, DefaultValue: "Suspended", Options: Options("Enabled", "Suspended")),
            F("VersioningConfig.EnableMfaDelete", "Form.MfaDelete", "Form.MfaDelete.Hint", ConfigurationFieldKind.Boolean),
            F("MfaCodes.SerialNumber", "Form.MfaSerialNumber", "Form.MfaSerialNumber.Hint",
                RequiredWhenPath: "VersioningConfig.EnableMfaDelete", RequiredWhenValue: "True"),
            F("MfaCodes.AuthenticationValue", "Form.MfaAuthenticationCode", "Form.MfaAuthenticationCode.Hint",
                RequiredWhenPath: "VersioningConfig.EnableMfaDelete", RequiredWhenValue: "True")
        ], []),
        "encryption" => new([
            F("ServerSideEncryptionConfiguration", "Form.EnableEncryption", "Form.EnableEncryption.Hint", ConfigurationFieldKind.ObjectBoolean)
        ], [
            G("Form.EncryptionRules", "Form.EncryptionRules.Hint", "ServerSideEncryptionConfiguration.ServerSideEncryptionRules", "Form.EncryptionRule", "ServerSideEncryptionByDefault.ServerSideEncryptionAlgorithm", [
                F("ServerSideEncryptionByDefault.ServerSideEncryptionAlgorithm", "Form.EncryptionAlgorithm", Kind: ConfigurationFieldKind.Choice, Required: true,
                    DefaultValue: "AES256", Options: Options("AES256", "aws:kms", "aws:kms:dsse")),
                F("ServerSideEncryptionByDefault.ServerSideEncryptionKeyManagementServiceKeyId", "Form.KmsKeyId", "Form.KmsKeyId.Hint"),
                F("BucketKeyEnabled", "Form.BucketKeyEnabled", Kind: ConfigurationFieldKind.Boolean, DefaultValue: "true")
            ], 1)
        ], DeleteWhenDisabled: true),
        "logging" => new([
            F("LoggingConfig", "Form.EnableLogging", "Form.EnableLogging.Hint", ConfigurationFieldKind.ObjectBoolean, PresencePath: "LoggingConfig.TargetBucketName"),
            F("LoggingConfig.TargetBucketName", "Form.TargetBucket", "Form.TargetBucket.Hint",
                RequiredWhenPath: "LoggingConfig", RequiredWhenValue: "*"),
            F("LoggingConfig.TargetPrefix", "Form.TargetPrefix", "Form.TargetPrefix.Hint", DefaultValue: "logs/")
        ], [
            G("Form.TargetGrants", "Form.TargetGrants.Hint", "LoggingConfig.Grants", "Form.Grant", "Permission", [
                F("Grantee.Type", "Form.GranteeType", Kind: ConfigurationFieldKind.Choice, Required: true,
                    Options: Options("CanonicalUser", "AmazonCustomerByEmail", "Group")),
                F("Grantee.CanonicalUser", "Form.CanonicalUser"),
                F("Grantee.EmailAddress", "Form.EmailAddress"),
                F("Grantee.URI", "Form.GroupUri"),
                F("Permission", "Form.Permission", Kind: ConfigurationFieldKind.Choice, Required: true,
                    Options: Options("FULL_CONTROL", "READ", "WRITE"))
            ])
        ]),
        "website" => new([
            F("WebsiteConfiguration", "Form.EnableWebsite", "Form.EnableWebsite.Hint", ConfigurationFieldKind.ObjectBoolean),
            F("WebsiteConfiguration.IndexDocumentSuffix", "Form.IndexDocument", "Form.IndexDocument.Hint", DefaultValue: "index.html"),
            F("WebsiteConfiguration.ErrorDocument", "Form.ErrorDocument", "Form.ErrorDocument.Hint"),
            F("WebsiteConfiguration.RedirectAllRequestsTo.HostName", "Form.RedirectHostName", "Form.RedirectHostName.Hint"),
            F("WebsiteConfiguration.RedirectAllRequestsTo.Protocol", "Form.RedirectProtocol", Kind: ConfigurationFieldKind.Choice,
                Options: Options("", "http", "https"))
        ], [
            G("Form.RoutingRules", "Form.RoutingRules.Hint", "WebsiteConfiguration.RoutingRules", "Form.RoutingRule", "Condition.KeyPrefixEquals", [
                F("Condition.KeyPrefixEquals", "Form.ConditionPrefix"),
                F("Condition.HttpErrorCodeReturnedEquals", "Form.ConditionErrorCode"),
                F("Redirect.HostName", "Form.RedirectHostName"),
                F("Redirect.Protocol", "Form.RedirectProtocol", Kind: ConfigurationFieldKind.Choice, Options: Options("", "http", "https")),
                F("Redirect.HttpRedirectCode", "Form.RedirectCode"),
                F("Redirect.ReplaceKeyPrefixWith", "Form.ReplacePrefixWith"),
                F("Redirect.ReplaceKeyWith", "Form.ReplaceKeyWith")
            ])
        ], DeleteWhenDisabled: true),
        "requestPayment" => new([
            F("RequestPaymentConfiguration.Payer", "Form.Payer", Kind: ConfigurationFieldKind.Choice, Required: true,
                DefaultValue: "BucketOwner", Options: Options("BucketOwner", "Requester"))
        ], []),
        "acceleration" => new([
            F("AccelerateConfiguration.Status", "Form.AccelerationStatus", Kind: ConfigurationFieldKind.Choice, Required: true,
                DefaultValue: "Suspended", Options: Options("Enabled", "Suspended"))
        ], []),
        "objectLock" => new([
            F("ObjectLockConfiguration.ObjectLockEnabled", "Form.ObjectLockEnabled", "Form.ObjectLockEnabled.Hint", ConfigurationFieldKind.Choice,
                DefaultValue: "Enabled", Options: Options("Enabled")),
            F("ObjectLockConfiguration.Rule.DefaultRetention.Mode", "Form.RetentionMode", Kind: ConfigurationFieldKind.Choice,
                Options: Options("", "GOVERNANCE", "COMPLIANCE")),
            F("ObjectLockConfiguration.Rule.DefaultRetention.Days", "Form.RetentionDays", Kind: ConfigurationFieldKind.Integer, Minimum: 1),
            F("ObjectLockConfiguration.Rule.DefaultRetention.Years", "Form.RetentionYears", Kind: ConfigurationFieldKind.Integer, Minimum: 1)
        ], []),
        "tags" => new([], [
            G("Form.Tags", "Form.Tags.Hint", "TagSet", "Form.Tag", "Key", [
                F("Key", "Form.TagKey", Required: true),
                F("Value", "Form.TagValue")
            ], 1)
        ]),
        "notifications" => new([], [
            NotificationGroup("Form.TopicNotifications", "TopicConfigurations", "Topic"),
            NotificationGroup("Form.QueueNotifications", "QueueConfigurations", "Queue"),
            NotificationGroup("Form.LambdaNotifications", "LambdaFunctionConfigurations", "FunctionArn")
        ]),
        "replication" => new([
            F("Configuration.Role", "Form.ReplicationRole", "Form.ReplicationRole.Hint", Required: true)
        ], [
            G("Form.ReplicationRules", "Form.ReplicationRules.Hint", "Configuration.Rules", "Form.ReplicationRule", "Id", [
                F("Id", "Form.RuleId", Required: true),
                F("Prefix", "Form.Prefix", "Form.Prefix.Hint"),
                F("Status", "Form.Status", Kind: ConfigurationFieldKind.Choice, Required: true, DefaultValue: "Enabled", Options: Options("Enabled", "Disabled")),
                F("Priority", "Form.Priority", Kind: ConfigurationFieldKind.Integer),
                F("Destination.BucketArn", "Form.DestinationBucketArn", Required: true),
                F("Destination.StorageClass", "Form.DestinationStorageClass", Kind: ConfigurationFieldKind.Choice,
                    Options: Options("", "STANDARD", "REDUCED_REDUNDANCY", "STANDARD_IA", "ONEZONE_IA", "INTELLIGENT_TIERING", "GLACIER", "DEEP_ARCHIVE", "GLACIER_IR")),
                F("DeleteMarkerReplication.Status", "Form.DeleteMarkerReplication", Kind: ConfigurationFieldKind.Choice,
                    Options: Options("", "Enabled", "Disabled")),
                F("ExistingObjectReplication.Status", "Form.ExistingObjectReplication", Kind: ConfigurationFieldKind.Choice,
                    Options: Options("", "Enabled", "Disabled"))
            ], 1)
        ]),
        "intelligentTiering" => new([
            F("IntelligentTieringConfiguration.IntelligentTieringId", "Form.ConfigurationId", Required: true),
            F("IntelligentTieringConfiguration.Status", "Form.Status", Kind: ConfigurationFieldKind.Choice, Required: true,
                DefaultValue: "Enabled", Options: Options("Enabled", "Disabled")),
            F("IntelligentTieringConfiguration.IntelligentTieringFilter.IntelligentTieringFilterPredicate.Prefix", "Form.Prefix", "Form.Prefix.Hint"),
            F("IntelligentTieringConfiguration.Tierings[0].Days", "Form.ArchiveAccessDays", Kind: ConfigurationFieldKind.Integer, Required: true, DefaultValue: "90", Minimum: 90),
            F("IntelligentTieringConfiguration.Tierings[0].AccessTier", "Form.AccessTier", Kind: ConfigurationFieldKind.Choice, Required: true,
                DefaultValue: "ARCHIVE_ACCESS", Options: Options("ARCHIVE_ACCESS", "DEEP_ARCHIVE_ACCESS")),
            F("IntelligentTieringConfiguration.Tierings[1].Days", "Form.DeepArchiveDays", Kind: ConfigurationFieldKind.Integer, Minimum: 180),
            F("IntelligentTieringConfiguration.Tierings[1].AccessTier", "Form.DeepArchiveTier", Kind: ConfigurationFieldKind.Choice,
                Options: Options("", "DEEP_ARCHIVE_ACCESS"))
        ], []),
        "inventory" => new([
            F("InventoryConfiguration.InventoryId", "Form.ConfigurationId", Required: true),
            F("InventoryConfiguration.IsEnabled", "Form.Enabled", Kind: ConfigurationFieldKind.Boolean, DefaultValue: "true"),
            F("InventoryConfiguration.InventoryFilter.InventoryFilterPredicate.Prefix", "Form.Prefix", "Form.Prefix.Hint"),
            F("InventoryConfiguration.IncludedObjectVersions", "Form.IncludedObjectVersions", Kind: ConfigurationFieldKind.Choice, Required: true,
                DefaultValue: "Current", Options: Options("All", "Current")),
            F("InventoryConfiguration.Schedule.Frequency", "Form.ScheduleFrequency", Kind: ConfigurationFieldKind.Choice, Required: true,
                DefaultValue: "Weekly", Options: Options("Daily", "Weekly")),
            F("InventoryConfiguration.Destination.S3BucketDestination.BucketName", "Form.DestinationBucketArn", Required: true),
            F("InventoryConfiguration.Destination.S3BucketDestination.InventoryFormat", "Form.InventoryFormat", Kind: ConfigurationFieldKind.Choice, Required: true,
                DefaultValue: "CSV", Options: Options("CSV", "ORC", "Parquet")),
            F("InventoryConfiguration.Destination.S3BucketDestination.Prefix", "Form.DestinationPrefix"),
            F("InventoryConfiguration.Destination.S3BucketDestination.AccountId", "Form.DestinationAccountId"),
            F("InventoryConfiguration.InventoryOptionalFields", "Form.OptionalFields", "Form.OptionalFields.Hint", ConfigurationFieldKind.TextList)
        ], []),
        "metrics" => new([
            F("MetricsConfiguration.MetricsId", "Form.ConfigurationId", Required: true),
            F("MetricsConfiguration.MetricsFilter.MetricsFilterPredicate.Prefix", "Form.Prefix", "Form.Prefix.Hint")
        ], []),
        "analytics" => new([
            F("AnalyticsConfiguration.AnalyticsId", "Form.ConfigurationId", Required: true),
            F("AnalyticsConfiguration.AnalyticsFilter.AnalyticsFilterPredicate.Prefix", "Form.Prefix", "Form.Prefix.Hint"),
            F("AnalyticsConfiguration.StorageClassAnalysis.DataExport.Destination.S3BucketDestination.BucketName", "Form.DestinationBucketArn", Required: true),
            F("AnalyticsConfiguration.StorageClassAnalysis.DataExport.Destination.S3BucketDestination.Format", "Form.ExportFormat", Kind: ConfigurationFieldKind.Choice,
                Required: true, DefaultValue: "CSV", Options: Options("CSV")),
            F("AnalyticsConfiguration.StorageClassAnalysis.DataExport.Destination.S3BucketDestination.Prefix", "Form.DestinationPrefix"),
            F("AnalyticsConfiguration.StorageClassAnalysis.DataExport.OutputSchemaVersion", "Form.OutputSchemaVersion", Kind: ConfigurationFieldKind.Choice,
                Required: true, DefaultValue: "V_1", Options: Options("V_1"))
        ], []),
        _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, Localization.Get("Validation.UnknownAdvancedOperation"))
    };

    private static ConfigurationGroupSchema NotificationGroup(string title, string path, string destination) =>
        G(title, "Form.Notifications.Hint", path, "Form.Notification", destination, [
            F(destination, "Form.DestinationArn", Required: true),
            F("Events", "Form.Events", "Form.Events.Hint", ConfigurationFieldKind.TextList, true)
        ]);

    private static ConfigurationFieldSchema F(
        string path,
        string label,
        string hint = "",
        ConfigurationFieldKind Kind = ConfigurationFieldKind.Text,
        bool Required = false,
        string DefaultValue = "",
        int Minimum = 0,
        IReadOnlyList<ConfigurationOption>? Options = null,
        string RequiredWhenPath = "",
        string RequiredWhenValue = "",
        string PresencePath = "",
        bool EmptyUsesDefault = false) => new(
            path, Localization.Get(label), hint.Length == 0 ? "" : Localization.Get(hint), Kind, Required, DefaultValue,
            Minimum, Options, RequiredWhenPath, RequiredWhenValue, PresencePath, EmptyUsesDefault);

    private static ConfigurationGroupSchema G(
        string title,
        string description,
        string path,
        string itemTitle,
        string titleField,
        IReadOnlyList<ConfigurationFieldSchema> fields,
        int minimumItems = 0) => new(
            Localization.Get(title), description.Length == 0 ? "" : Localization.Get(description), path,
            Localization.Get(itemTitle), titleField, fields, minimumItems);

    private static IReadOnlyList<ConfigurationOption> Options(params string[] values) =>
        values.Select(value => new ConfigurationOption(value, Localization.Get(value.Length == 0 ? "Form.Option.Unspecified" : $"Form.Option.{value}"))).ToList();
}
