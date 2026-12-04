namespace S3Viewer.Services;

/// <summary>Guards for handing downloaded objects to the operating system's default handler.</summary>
public static class LocalFileSafety
{
    // Types the shell runs as code (or that point at code) instead of opening in a viewer.
    private static readonly HashSet<string> ExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        // Windows
        ".exe", ".com", ".scr", ".pif", ".cpl", ".msi", ".msp", ".mst", ".bat", ".cmd", ".ps1", ".psm1",
        ".psd1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".lnk", ".url", ".reg", ".inf",
        ".scf", ".application", ".appref-ms", ".appx", ".appxbundle", ".msix", ".msixbundle", ".gadget",
        ".jar", ".chm", ".settingcontent-ms", ".library-ms", ".search-ms",
        // macOS
        ".app", ".command", ".tool", ".pkg", ".mpkg", ".terminal", ".workflow", ".scpt", ".scptd",
        // Linux and Unix shells
        ".sh", ".bash", ".zsh", ".csh", ".ksh", ".run", ".bin", ".appimage", ".desktop", ".deb", ".rpm",
        // Interpreted scripts commonly associated with an interpreter
        ".py", ".pyw", ".pl", ".rb", ".php"
    };

    /// <summary>True when opening <paramref name="fileName"/> with the shell may execute it.</summary>
    public static bool MayExecute(string fileName)
    {
        // Windows ignores trailing dots and spaces, so "run.exe." still launches run.exe.
        return ExecutableExtensions.Contains(Path.GetExtension(fileName.TrimEnd('.', ' ')));
    }

    /// <summary>Best-effort removal of temporary copies older than <paramref name="age"/>.</summary>
    public static void DeleteStaleDirectories(string root, TimeSpan age)
    {
        if (!Directory.Exists(root)) return;
        var cutoff = DateTime.UtcNow - age;
        foreach (var directory in Directory.EnumerateDirectories(root))
        {
            try
            {
                if (Directory.GetLastWriteTimeUtc(directory) < cutoff) Directory.Delete(directory, true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Still open in another application; try again next time.
            }
        }
    }
}
