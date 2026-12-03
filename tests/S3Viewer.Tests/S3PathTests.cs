using Avalonia.Headless.XUnit;
using S3Viewer.Services;
using Xunit;

namespace S3Viewer.Tests;

public sealed class S3PathTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("photos", "photos/")]
    [InlineData("/photos/2026", "photos/2026/")]
    [InlineData("photos\\2026\\", "photos/2026/")]
    public void NormalizePrefixProducesS3Prefix(string? input, string expected) =>
        Assert.Equal(expected, S3Path.NormalizePrefix(input));

    [Fact]
    public void ParentPrefixRemovesOnlyLastSegment() =>
        Assert.Equal("a/b/", S3Path.ParentPrefix("a/b/c/"));

    [Fact]
    public void ReplacePrefixPreservesRelativeKey() =>
        Assert.Equal("archive/2026/file.txt", S3Path.ReplacePrefix("photos/2026/file.txt", "photos/", "archive/"));

    [Fact]
    public void ReplacePrefixRejectsForeignKey() =>
        Assert.Throws<ArgumentException>(() => S3Path.ReplacePrefix("private/file.txt", "photos/", "archive/"));

    [Fact]
    public void SafeLocalPathRejectsTraversal() =>
        Assert.Throws<ArgumentException>(() => S3Path.SafeLocalPath("downloads", "../outside.txt"));

    [Fact]
    public void SafeLocalPathKeepsNestedObjectInsideRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var result = S3Path.SafeLocalPath(root, "a/b/file.txt");
        Assert.StartsWith(Path.GetFullPath(root), result, StringComparison.OrdinalIgnoreCase);
    }

    [AvaloniaTheory]
    [InlineData("a:b.txt")]
    [InlineData("docs/CON")]
    [InlineData("docs/nul.txt")]
    [InlineData("trailing./file.txt")]
    [InlineData("name ")]
    public void SafeLocalPathRejectsNamesWindowsCannotStore(string key) =>
        Assert.Throws<InvalidOperationException>(() => S3Path.SafeLocalPath(Path.GetTempPath(), key));
}
