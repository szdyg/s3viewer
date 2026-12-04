using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using Avalonia.Headless.XUnit;
using Moq;
using S3Viewer.Models;
using S3Viewer.Services;
using S3Viewer.ViewModels;
using Xunit;

namespace S3Viewer.Tests;

public sealed class S3ServiceSafetyTests
{
    [AvaloniaTheory]
    [InlineData("docs/", "docs/", "docs/archive/")]
    [InlineData("", "", "archive/")]
    [InlineData("docs/", "", "docs/")]
    public async Task CopyingFolderIntoItsOwnSubfolderIsRejectedBeforeAnyCopy(string key, string sourcePrefix, string destinationPrefix)
    {
        var client = ListingClient("docs/a.txt", "docs/archive/a.txt");
        using var service = new S3Service(client.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CopyObjectsAsync("bucket", [key], sourcePrefix, "bucket", destinationPrefix, deleteSource: true));

        client.Verify(c => c.CopyObjectAsync(It.IsAny<CopyObjectRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        client.Verify(c => c.DeleteObjectsAsync(It.IsAny<DeleteObjectsRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [AvaloniaFact]
    public async Task CopyWhoseDestinationIsAnotherPendingSourceIsRejected()
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetObjectMetadataAsync("bucket", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetObjectMetadataResponse { ContentLength = 1 });
        using var service = new S3Service(client.Object);

        // "a.txt" -> "x/a.txt" would overwrite the selected "x/a.txt" before it is copied to "x/x/a.txt".
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CopyObjectsAsync("bucket", ["a.txt", "x/a.txt"], "", "bucket", "x/", deleteSource: false));

        client.Verify(c => c.CopyObjectAsync(It.IsAny<CopyObjectRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CopyIntoSiblingFolderStillRuns()
    {
        var client = ListingClient("docs/a.txt");
        client.Setup(c => c.GetObjectMetadataAsync(It.IsAny<GetObjectMetadataRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetObjectMetadataResponse { ContentLength = 1 });
        client.Setup(c => c.CopyObjectAsync(It.IsAny<CopyObjectRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CopyObjectResponse());
        using var service = new S3Service(client.Object);

        await service.CopyObjectsAsync("bucket", ["docs/"], "", "bucket", "docs-archive/", deleteSource: false);

        client.Verify(c => c.CopyObjectAsync(It.Is<CopyObjectRequest>(r => r.DestinationKey == "docs-archive/docs/a.txt"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [AvaloniaFact]
    public async Task DownloadOfFileAndFolderWithSameNameFailsBeforeWriting()
    {
        var root = TempDirectory();
        var client = ListingClient("a", "a/b");
        using var service = new S3Service(client.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DownloadObjectsAsync("bucket", [""], root));

        client.Verify(c => c.GetObjectAsync(It.IsAny<GetObjectRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    [AvaloniaFact]
    public async Task DownloadIntoPathOccupiedByExistingFileFailsBeforeWriting()
    {
        var root = TempDirectory();
        await File.WriteAllTextAsync(Path.Combine(root, "a"), "keep");
        var client = ListingClient("a/b", "c");
        using var service = new S3Service(client.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DownloadObjectsAsync("bucket", [""], root));

        client.Verify(c => c.GetObjectAsync(It.IsAny<GetObjectRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Equal("keep", await File.ReadAllTextAsync(Path.Combine(root, "a")));
    }

    [Fact]
    public async Task DownloadPathsAreRelativeToTheBrowsedPrefix()
    {
        var root = TempDirectory();
        var client = ListingClient("a/b/", "a/b/c/x.txt");
        client.Setup(c => c.GetObjectAsync(It.IsAny<GetObjectRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new GetObjectResponse { ResponseStream = new MemoryStream("abc"u8.ToArray()), ContentLength = 3 });
        using var service = new S3Service(client.Object);

        await service.DownloadObjectsAsync("bucket", ["a/b/c/"], root, "a/b/");

        Assert.Equal("abc", await File.ReadAllTextAsync(Path.Combine(root, "c", "x.txt")));
        Assert.False(Directory.Exists(Path.Combine(root, "a")));
    }

    [AvaloniaFact]
    public async Task DownloadSyncRejectsFileAndFolderWithSameNameBeforeWriting()
    {
        var root = TempDirectory();
        var client = ListingClient("a", "a/b");
        using var service = new S3Service(client.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SynchronizeAsync(
            new SyncOptions(root, "bucket", "", SyncDirection.Download, false, false)));

        client.Verify(c => c.GetObjectAsync(It.IsAny<GetObjectRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task FolderUploadKeepsTheFolderNameInKeys()
    {
        var parent = TempDirectory();
        var folder = Path.Combine(parent, "photos");
        Directory.CreateDirectory(Path.Combine(folder, "2024"));
        await File.WriteAllTextAsync(Path.Combine(folder, "2024", "a.jpg"), "abc");
        var keys = new List<string>();
        var client = UploadClient(keys);
        using var service = new S3Service(client.Object);

        await service.UploadDirectoryAsync(folder + Path.DirectorySeparatorChar, "bucket", "albums/");

        Assert.Equal("albums/photos/2024/a.jpg", Assert.Single(keys));
    }

    [Fact]
    public async Task UploadSyncAlignsLocalTimestampSoTheFileIsNotDownloadedAgain()
    {
        var root = TempDirectory();
        var file = Path.Combine(root, "a.txt");
        await File.WriteAllTextAsync(file, "abc");
        var remoteTime = DateTime.UtcNow.AddMinutes(5);
        var client = UploadClient([]);
        client.Setup(c => c.ListObjectsV2Async(It.IsAny<ListObjectsV2Request>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListObjectsV2Response { S3Objects = [] });
        client.Setup(c => c.GetObjectMetadataAsync(It.IsAny<GetObjectMetadataRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetObjectMetadataResponse { LastModified = remoteTime });
        using var service = new S3Service(client.Object);

        await service.SynchronizeAsync(new SyncOptions(root, "bucket", "", SyncDirection.Upload, false, false));

        Assert.Equal(remoteTime, File.GetLastWriteTimeUtc(file), TimeSpan.FromMilliseconds(1));
    }

    [Theory]
    [InlineData("=HYPERLINK(\"x\")", "\"'=HYPERLINK(\"\"x\"\")\"")]
    [InlineData("+1", "\"'+1\"")]
    [InlineData("-1", "\"'-1\"")]
    [InlineData("@SUM(A1)", "\"'@SUM(A1)\"")]
    [InlineData("docs/a.txt", "\"docs/a.txt\"")]
    [InlineData("", "\"\"")]
    public void CsvFieldsCannotStartFormulas(string value, string expected) =>
        Assert.Equal(expected, S3Service.EscapeCsv(value));

    [Fact]
    public async Task MetadataUpdateKeepsKmsEncryptionAndToleratesMissingAclSupport()
    {
        var client = new Mock<IAmazonS3>();
        CopyObjectRequest? copy = null;
#pragma warning disable CS0618
        client.Setup(c => c.GetACLAsync(It.IsAny<GetACLRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonS3Exception("no acl") { StatusCode = HttpStatusCode.NotImplemented, ErrorCode = "NotImplemented" });
#pragma warning restore CS0618
        client.Setup(c => c.GetObjectMetadataAsync(It.IsAny<GetObjectMetadataRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetObjectMetadataResponse
            {
                ServerSideEncryptionMethod = ServerSideEncryptionMethod.AWSKMS,
                ServerSideEncryptionKeyManagementServiceKeyId = "arn:aws:kms:us-east-1:111122223333:key/k",
                BucketKeyEnabled = true
            });
        client.Setup(c => c.CopyObjectAsync(It.IsAny<CopyObjectRequest>(), It.IsAny<CancellationToken>()))
            .Callback<CopyObjectRequest, CancellationToken>((request, _) => copy = request)
            .ReturnsAsync(new CopyObjectResponse());
        using var service = new S3Service(client.Object);
        var metadata = new ObjectMetadataModel("f", 1, "text/plain", "", "", "", "", "", "", "e", null, null, new Dictionary<string, string>());

        await service.UpdateObjectMetadataAsync("bucket", "f", metadata, "e");

        Assert.Equal(ServerSideEncryptionMethod.AWSKMS, copy!.ServerSideEncryptionMethod);
        Assert.Equal("arn:aws:kms:us-east-1:111122223333:key/k", copy.ServerSideEncryptionKeyManagementServiceKeyId);
        Assert.True(copy.BucketKeyEnabled);
#pragma warning disable CS0618
        client.Verify(c => c.PutACLAsync(It.IsAny<PutACLRequest>(), It.IsAny<CancellationToken>()), Times.Never);
#pragma warning restore CS0618
    }

    [AvaloniaFact]
    public async Task PropertiesLoadWhenServiceLacksTaggingAndAcls()
    {
        var notImplemented = new AmazonS3Exception("not implemented") { StatusCode = HttpStatusCode.NotImplemented, ErrorCode = "NotImplemented" };
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetObjectMetadataAsync("bucket", "f", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetObjectMetadataResponse { ContentLength = 1 });
        client.Setup(c => c.GetObjectTaggingAsync(It.IsAny<GetObjectTaggingRequest>(), It.IsAny<CancellationToken>())).ThrowsAsync(notImplemented);
#pragma warning disable CS0618
        client.Setup(c => c.GetACLAsync(It.IsAny<GetACLRequest>(), It.IsAny<CancellationToken>())).ThrowsAsync(notImplemented);
#pragma warning restore CS0618
        client.Setup(c => c.GetObjectRetentionAsync(It.IsAny<GetObjectRetentionRequest>(), It.IsAny<CancellationToken>())).ThrowsAsync(notImplemented);
        client.Setup(c => c.GetObjectLegalHoldAsync(It.IsAny<GetObjectLegalHoldRequest>(), It.IsAny<CancellationToken>())).ThrowsAsync(notImplemented);
        client.Setup(c => c.ListVersionsAsync(It.IsAny<ListVersionsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListVersionsResponse { Versions = [new S3ObjectVersion { Key = "f", VersionId = "v1" }] });
        using var service = new S3Service(client.Object);
        var model = new ObjectPropertiesViewModel(service, "bucket", "f");

        await model.LoadAsync();

        Assert.Equal("", model.Error);
        Assert.Single(model.Versions);
    }

    [AvaloniaFact]
    public async Task MissingBucketIsAnErrorNotAnEmptyConfiguration()
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetCORSConfigurationAsync(It.IsAny<GetCORSConfigurationRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonS3Exception("missing") { StatusCode = HttpStatusCode.NotFound, ErrorCode = "NoSuchBucket" });
        using var service = new S3Service(client.Object);

        var error = await Assert.ThrowsAsync<AmazonS3Exception>(() => service.LoadAdvancedAsync("cors", "bucket"));
        Assert.Equal("NoSuchBucket", error.ErrorCode);
    }

    [Theory]
    [InlineData("setup.exe", true)]
    [InlineData("run.BAT", true)]
    [InlineData("trick.exe.", true)]
    [InlineData("install.sh", true)]
    [InlineData("shortcut.lnk", true)]
    [InlineData("report.pdf", false)]
    [InlineData("photo.jpg", false)]
    [InlineData("notes.txt", false)]
    public void ExecutableFileTypesRequireConfirmationBeforeOpening(string name, bool expected) =>
        Assert.Equal(expected, LocalFileSafety.MayExecute(name));

    private static Mock<IAmazonS3> ListingClient(params string[] keys)
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.ListObjectsV2Async(It.IsAny<ListObjectsV2Request>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ListObjectsV2Request request, CancellationToken _) => new ListObjectsV2Response
            {
                S3Objects = keys.Where(key => key.StartsWith(request.Prefix ?? "", StringComparison.Ordinal))
                    .Select(key => new S3Object { Key = key, Size = key.EndsWith('/') ? 0 : 3 }).ToList()
            });
        return client;
    }

    private static Mock<IAmazonS3> UploadClient(List<string> keys)
    {
        var client = new Mock<IAmazonS3>();
        client.SetupGet(c => c.Config).Returns(new AmazonS3Config { RegionEndpoint = Amazon.RegionEndpoint.USEast1 });
        client.Setup(c => c.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>()))
            .Callback<PutObjectRequest, CancellationToken>((request, _) => keys.Add(request.Key))
            .ReturnsAsync(new PutObjectResponse());
        return client;
    }

    private static string TempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "S3ViewerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
