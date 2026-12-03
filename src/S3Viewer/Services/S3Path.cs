namespace S3Viewer.Services;

public static class S3Path
{
    public static string NormalizePrefix(string? value)
    {
        var prefix = (value ?? "").Replace('\\', '/').TrimStart('/');
        if (prefix.Length > 0 && !prefix.EndsWith('/')) prefix += "/";
        ValidateSegments(prefix);
        return prefix;
    }

    public static string Combine(string? prefix, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException(Localization.Get("Validation.NameRequired"), nameof(name));
        name = name.Replace('\\', '/').Trim('/');
        ValidateSegments(name);
        return NormalizePrefix(prefix) + name;
    }

    public static string ParentPrefix(string? prefix)
    {
        var normalized = NormalizePrefix(prefix);
        if (normalized.Length == 0) return "";
        return normalized.TrimEnd('/').Split('/', StringSplitOptions.RemoveEmptyEntries) is { Length: > 1 } parts
            ? string.Join('/', parts[..^1]) + "/"
            : "";
    }

    public static string ReplacePrefix(string key, string sourcePrefix, string destinationPrefix)
    {
        var source = NormalizePrefix(sourcePrefix);
        var destination = NormalizePrefix(destinationPrefix);
        if (source.Length > 0 && !key.StartsWith(source, StringComparison.Ordinal))
            throw new ArgumentException(Localization.Format("Validation.KeyOutsidePrefix", key, source), nameof(key));
        return destination + key[source.Length..];
    }

    /// <summary>True for zero-byte "folder" placeholder keys such as <c>photos/2024/</c>.</summary>
    public static bool IsFolderMarker(string key) => key.EndsWith('/');

    public static string SafeLocalPath(string root, string key)
    {
        if (string.IsNullOrWhiteSpace(root)) throw new ArgumentException(Localization.Get("Validation.LocalDirectoryRequired"), nameof(root));
        ValidateSegments(key);
        ValidateWindowsSegments(key);
        var fullRoot = Path.GetFullPath(root);
        var relative = key.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        var result = Path.GetFullPath(Path.Combine(fullRoot, relative));
        var rootWithSeparator = fullRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!result.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(Localization.Format("Validation.UnsafeDownloadPath", key));
        return result;
    }

    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();

    // Names Windows silently rewrites or reserves: ':' would write an NTFS alternate data stream,
    // trailing dots/spaces are stripped (colliding with other keys), and device names never open.
    private static void ValidateWindowsSegments(string key)
    {
        foreach (var segment in key.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var stem = segment.Split('.')[0].TrimEnd(' ');
            var reserved = stem.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" ||
                (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
                                      stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
                 stem[3] is >= '1' and <= '9');
            if (segment.IndexOfAny(InvalidFileNameChars) >= 0 || segment.EndsWith('.') || segment.EndsWith(' ') || reserved)
                throw new InvalidOperationException(Localization.Format("Validation.UnsupportedLocalName", key));
        }
    }

    private static void ValidateSegments(string value)
    {
        if (value.Split('/').Any(segment => segment is "." or ".."))
            throw new ArgumentException(Localization.Get("Validation.DotSegments"), nameof(value));
    }
}
