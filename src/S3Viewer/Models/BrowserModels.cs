using S3Viewer.Services;

namespace S3Viewer.Models;

public sealed record BucketItem(string Name, DateTimeOffset? CreationDate)
{
    public string CreatedText => CreationDate?.LocalDateTime.ToString("MMM d, yyyy, h:mm tt") ?? "—";
}

public sealed class ObjectItem
{
    public required string Key { get; init; }
    public required string DisplayName { get; init; }
    public long? Size { get; init; }
    public DateTimeOffset? LastModified { get; init; }
    public string ETag { get; init; } = "";
    public string StorageClass { get; init; } = "";
    public bool IsFolder { get; init; }
    public string VersionId { get; init; } = "";
    public bool IsDeleteMarker { get; init; }
    public bool IsLatest { get; init; } = true;
    public string Owner { get; init; } = "";

    public string SizeText => IsFolder ? "—" : FormatSize(Size);
    public string ModifiedText => LastModified?.LocalDateTime.ToString("MMM d, yyyy, h:mm tt") ?? "—";
    public string Kind => IsFolder
        ? Localization.Get("Model.Folder")
        : IsDeleteMarker ? Localization.Get("Model.DeleteMarker") : Localization.Get("Model.File");
    public string VersionText => string.IsNullOrEmpty(VersionId) ? Localization.Get("Model.Current") : VersionId;

    public static string FormatSize(long? bytes)
    {
        if (bytes is null) return "—";
        string[] units = ["B", "KB", "MB", "GB", "TB", "PB"];
        double value = bytes.Value;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return $"{value:0.##} {units[unit]}";
    }
}

public sealed record ObjectPage(IReadOnlyList<ObjectItem> Items, string? NextToken, bool IsTruncated);
