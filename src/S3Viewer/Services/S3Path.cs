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
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A name is required.", nameof(name));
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
            throw new ArgumentException($"Key '{key}' is outside source prefix '{source}'.", nameof(key));
        return destination + key[source.Length..];
    }

    public static string SafeLocalPath(string root, string key)
    {
        if (string.IsNullOrWhiteSpace(root)) throw new ArgumentException("A local directory is required.", nameof(root));
        ValidateSegments(key);
        var fullRoot = Path.GetFullPath(root);
        var relative = key.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        var result = Path.GetFullPath(Path.Combine(fullRoot, relative));
        var rootWithSeparator = fullRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!result.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Object key '{key}' resolves outside the download directory.");
        return result;
    }

    private static void ValidateSegments(string value)
    {
        if (value.Split('/').Any(segment => segment is "." or ".."))
            throw new ArgumentException("Dot path segments are not supported.", nameof(value));
    }
}
