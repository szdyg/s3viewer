namespace S3Viewer.Models;

public sealed record AdvancedOperationDescriptor(
    string Id,
    string Title,
    string Group,
    string Description,
    bool CanRead = true,
    bool CanWrite = true,
    bool CanDelete = false,
    bool UsesConfigurationId = false);

public sealed record AdvancedDocument(string CurrentJson, string RequestJson, bool HasConfiguration = true);

public sealed record MultipartUploadItem(string Key, string UploadId, DateTimeOffset? Initiated, string StorageClass);

public enum SyncDirection
{
    Upload,
    Download,
    TwoWay
}

public sealed record SyncOptions(
    string LocalDirectory,
    string Bucket,
    string Prefix,
    SyncDirection Direction,
    bool DeleteMissing,
    bool CompareChecksum);
