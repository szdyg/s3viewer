using Avalonia.Headless.XUnit;
using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using Moq;
using S3Viewer.Models;
using S3Viewer.Services;
using Xunit;

namespace S3Viewer.Tests;

public sealed class S3ServiceRegressionTests
{
    [Fact]
    public void LocalSdkTimestampsAreConvertedNotRelabelled()
    {
        var utc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var converted = S3Service.ToDateTimeOffset(utc.ToLocalTime());

        Assert.Equal(utc, converted!.Value.UtcDateTime);
        Assert.Equal(TimeSpan.Zero, converted.Value.Offset);
        Assert.Equal(utc, S3Service.ToDateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Unspecified))!.Value.UtcDateTime);
        Assert.Null(S3Service.ToDateTimeOffset(default));
    }

    [Fact]
    public async Task DeleteObjectsOmitsEmptyVersionId()
    {
        var client = new Mock<IAmazonS3>();
        DeleteObjectsRequest? captured = null;
        client.Setup(c => c.ListObjectsV2Async(It.IsAny<ListObjectsV2Request>(), default))
            .ReturnsAsync(new ListObjectsV2Response { S3Objects = [new S3Object { Key = "docs/a.txt" }] });
        client.Setup(c => c.DeleteObjectsAsync(It.IsAny<DeleteObjectsRequest>(), default))
            .Callback<DeleteObjectsRequest, CancellationToken>((request, _) => captured = request)
            .ReturnsAsync(new DeleteObjectsResponse { DeleteErrors = [] });
        using var service = new S3Service(client.Object);

        await service.DeleteObjectsAsync("bucket", ["docs/"]);

        Assert.Null(Assert.Single(captured!.Objects).VersionId);
    }

    [Fact]
    public async Task DownloadingFolderWithMarkerCreatesDirectoryAndDownloadsFiles()
    {
        var root = TempDirectory();
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.ListObjectsV2Async(It.IsAny<ListObjectsV2Request>(), default))
            .ReturnsAsync(new ListObjectsV2Response
            {
                S3Objects =
                [
                    new S3Object { Key = "photos/", Size = 0 },
                    new S3Object { Key = "photos/empty/", Size = 0 },
                    new S3Object { Key = "photos/a.txt", Size = 3 }
                ]
            });
        client.Setup(c => c.GetObjectAsync(It.Is<GetObjectRequest>(r => r.Key == "photos/a.txt"), default))
            .ReturnsAsync(() => new GetObjectResponse { ResponseStream = new MemoryStream("abc"u8.ToArray()), ContentLength = 3 });
        using var service = new S3Service(client.Object);

        await service.DownloadObjectsAsync("bucket", ["photos/"], root);

        Assert.True(Directory.Exists(Path.Combine(root, "photos", "empty")));
        Assert.Equal("abc", await File.ReadAllTextAsync(Path.Combine(root, "photos", "a.txt")));
        client.Verify(c => c.GetObjectAsync(It.Is<GetObjectRequest>(r => r.Key.EndsWith('/')), It.IsAny<CancellationToken>()), Times.Never);
    }

    [AvaloniaFact]
    public async Task DownloadsThatCollideOnCaseInsensitivePathsFailBeforeWriting()
    {
        var root = TempDirectory();
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.ListObjectsV2Async(It.IsAny<ListObjectsV2Request>(), default))
            .ReturnsAsync(new ListObjectsV2Response
            {
                S3Objects = [new S3Object { Key = "README.md", Size = 1 }, new S3Object { Key = "Readme.md", Size = 1 }]
            });
        using var service = new S3Service(client.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DownloadObjectsAsync("bucket", [""], root));
        client.Verify(c => c.GetObjectAsync(It.IsAny<GetObjectRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task FailedDownloadLeavesNoPartialFileAndKeepsExistingFile()
    {
        var root = TempDirectory();
        var destination = Path.Combine(root, "file.bin");
        await File.WriteAllTextAsync(destination, "original");
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetObjectAsync(It.IsAny<GetObjectRequest>(), default))
            .ReturnsAsync(new GetObjectResponse { ResponseStream = new FailingStream(), ContentLength = 100 });
        using var service = new S3Service(client.Object);

        await Assert.ThrowsAsync<IOException>(() => service.DownloadObjectAsync("bucket", "file.bin", destination));

        Assert.Equal("original", await File.ReadAllTextAsync(destination));
        Assert.Single(Directory.GetFiles(root));
    }

    [Fact]
    public async Task ObjectVersionsAreListedForTheExactKeyOnly()
    {
        var client = new Mock<IAmazonS3>();
        ListVersionsRequest? captured = null;
        client.Setup(c => c.ListVersionsAsync(It.IsAny<ListVersionsRequest>(), default))
            .Callback<ListVersionsRequest, CancellationToken>((request, _) => captured = request)
            .ReturnsAsync(new ListVersionsResponse
            {
                Versions =
                [
                    new S3ObjectVersion { Key = "a.txt", VersionId = "v1" },
                    new S3ObjectVersion { Key = "a.txt.bak", VersionId = "v2" }
                ]
            });
        using var service = new S3Service(client.Object);

        var versions = await service.ListObjectVersionsAsync("bucket", "a.txt");

        Assert.Equal("a.txt", captured!.Prefix);
        Assert.Equal("v1", Assert.Single(versions).VersionId);
    }

    [AvaloniaFact]
    public async Task MovingObjectOntoItselfIsRejectedBeforeAnyCopyOrDelete()
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.ListObjectsV2Async(It.IsAny<ListObjectsV2Request>(), default))
            .ReturnsAsync(new ListObjectsV2Response { S3Objects = [new S3Object { Key = "docs/a.txt", Size = 1 }] });
        using var service = new S3Service(client.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CopyObjectsAsync("bucket", ["docs/"], "docs/", "bucket", "docs/", deleteSource: true));

        client.Verify(c => c.CopyObjectAsync(It.IsAny<CopyObjectRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        client.Verify(c => c.DeleteObjectsAsync(It.IsAny<DeleteObjectsRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [AvaloniaFact]
    public async Task RenameRefusesToOverwriteExistingObject()
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetObjectMetadataAsync(It.IsAny<GetObjectMetadataRequest>(), default))
            .ReturnsAsync(new GetObjectMetadataResponse());
        using var service = new S3Service(client.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RenameAsync("bucket", "a.txt", "b.txt"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RenameAsync("bucket", "a.txt", "a.txt"));

        client.Verify(c => c.CopyObjectAsync(It.IsAny<CopyObjectRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        client.Verify(c => c.DeleteObjectsAsync(It.IsAny<DeleteObjectsRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SingleCopyPreservesSourceStorageClass()
    {
        var client = new Mock<IAmazonS3>();
        CopyObjectRequest? captured = null;
        client.Setup(c => c.GetObjectMetadataAsync(It.IsAny<GetObjectMetadataRequest>(), default))
            .ReturnsAsync(new GetObjectMetadataResponse { ContentLength = 10, StorageClass = S3StorageClass.StandardInfrequentAccess });
        client.Setup(c => c.CopyObjectAsync(It.IsAny<CopyObjectRequest>(), default))
            .Callback<CopyObjectRequest, CancellationToken>((request, _) => captured = request)
            .ReturnsAsync(new CopyObjectResponse());
        using var service = new S3Service(client.Object);

        await service.CopyObjectAsync("bucket", "a.txt", "bucket", "b.txt");

        Assert.Equal(S3StorageClass.StandardInfrequentAccess, captured!.StorageClass);
    }

    [Fact]
    public async Task MultipartCopyCarriesMetadataAndAbortsEvenWhenCancelled()
    {
        var client = new Mock<IAmazonS3>();
        var metadata = new GetObjectMetadataResponse { ContentLength = 6L * 1024 * 1024 * 1024 };
        metadata.Headers.ContentType = "video/mp4";
        metadata.Headers.CacheControl = "max-age=60";
        metadata.Metadata["x-amz-meta-owner"] = "team";
        InitiateMultipartUploadRequest? initiated = null;
        CancellationToken abortToken = new(true);
        using var cancellation = new CancellationTokenSource();
        client.Setup(c => c.GetObjectMetadataAsync(It.IsAny<GetObjectMetadataRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(metadata);
        client.Setup(c => c.GetObjectTaggingAsync(It.IsAny<GetObjectTaggingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetObjectTaggingResponse { Tagging = [new Tag { Key = "k", Value = "v" }] });
        client.Setup(c => c.InitiateMultipartUploadAsync(It.IsAny<InitiateMultipartUploadRequest>(), It.IsAny<CancellationToken>()))
            .Callback<InitiateMultipartUploadRequest, CancellationToken>((request, _) => initiated = request)
            .ReturnsAsync(new InitiateMultipartUploadResponse { UploadId = "upload-1" });
        client.Setup(c => c.CopyPartAsync(It.IsAny<CopyPartRequest>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                cancellation.Cancel();
                return Task.FromException<CopyPartResponse>(new OperationCanceledException(cancellation.Token));
            });
        client.Setup(c => c.AbortMultipartUploadAsync("bucket", "copy.mp4", "upload-1", It.IsAny<CancellationToken>()))
            .Callback<string, string, string, CancellationToken>((_, _, _, token) => abortToken = token)
            .ReturnsAsync(new AbortMultipartUploadResponse());
        using var service = new S3Service(client.Object);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            service.CopyObjectAsync("bucket", "a.mp4", "bucket", "copy.mp4", ct: cancellation.Token));

        Assert.Equal("video/mp4", initiated!.ContentType);
        Assert.Equal("max-age=60", initiated.Headers.CacheControl);
        Assert.Equal("team", initiated.Metadata["owner"]);
        Assert.Equal("k", Assert.Single(initiated.TagSet).Key);
        Assert.False(abortToken.IsCancellationRequested);
        client.Verify(c => c.AbortMultipartUploadAsync("bucket", "copy.mp4", "upload-1", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task LocationErrorsArePropagatedInsteadOfBecomingCancellation()
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetBucketLocationAsync(It.IsAny<GetBucketLocationRequest>(), default))
            .ThrowsAsync(new AmazonS3Exception("denied") { StatusCode = HttpStatusCode.Forbidden, ErrorCode = "AccessDenied" });
        using var service = new S3Service(client.Object);

        var error = await Assert.ThrowsAsync<AmazonS3Exception>(() => service.LoadAdvancedAsync("location", "bucket"));
        Assert.Equal("AccessDenied", error.ErrorCode);
    }

    [Fact]
    public async Task LoggingTemplateKeepsCurrentConfiguration()
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetBucketLoggingAsync(It.IsAny<GetBucketLoggingRequest>(), default))
            .ReturnsAsync(new GetBucketLoggingResponse
            {
                BucketLoggingConfig = new S3BucketLoggingConfig { TargetBucketName = "log-target", TargetPrefix = "logs/" }
            });
        client.Setup(c => c.GetBucketAccelerateConfigurationAsync(It.IsAny<GetBucketAccelerateConfigurationRequest>(), default))
            .ReturnsAsync(new GetBucketAccelerateConfigurationResponse { Status = BucketAccelerateStatus.Enabled });
        client.Setup(c => c.GetBucketRequestPaymentAsync(It.IsAny<GetBucketRequestPaymentRequest>(), default))
            .ReturnsAsync(new GetBucketRequestPaymentResponse { Payer = "Requester" });
        using var service = new S3Service(client.Object);

        Assert.Contains("log-target", (await service.LoadAdvancedAsync("logging", "bucket")).RequestJson, StringComparison.Ordinal);
        Assert.Contains("Enabled", (await service.LoadAdvancedAsync("acceleration", "bucket")).RequestJson, StringComparison.Ordinal);
        Assert.Contains("Requester", (await service.LoadAdvancedAsync("requestPayment", "bucket")).RequestJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DownloadSyncDeleteMissingMatchesKeysCaseInsensitively()
    {
        var root = TempDirectory();
        var localFile = Path.Combine(root, "README.md");
        await File.WriteAllTextAsync(localFile, "abc");
        var remoteTime = DateTime.UtcNow.AddDays(-1);
        File.SetLastWriteTimeUtc(localFile, remoteTime);
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.ListObjectsV2Async(It.IsAny<ListObjectsV2Request>(), default))
            .ReturnsAsync(new ListObjectsV2Response
            {
                S3Objects = [new S3Object { Key = "Readme.md", Size = 3, LastModified = remoteTime.ToLocalTime() }]
            });
        using var service = new S3Service(client.Object);

        var changes = await service.SynchronizeAsync(
            new SyncOptions(root, "bucket", "", SyncDirection.Download, DeleteMissing: true, CompareChecksum: false));

        Assert.Equal(0, changes);
        Assert.True(File.Exists(localFile));
    }

    [AvaloniaFact]
    public async Task SyncRejectsRemoteKeysThatDifferOnlyByCase()
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.ListObjectsV2Async(It.IsAny<ListObjectsV2Request>(), default))
            .ReturnsAsync(new ListObjectsV2Response
            {
                S3Objects = [new S3Object { Key = "a.txt", Size = 1 }, new S3Object { Key = "A.txt", Size = 1 }]
            });
        using var service = new S3Service(client.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SynchronizeAsync(
            new SyncOptions(TempDirectory(), "bucket", "", SyncDirection.Download, false, false)));
    }

    [Fact]
    public void BlankRegionRemainsEmptyInClientConfiguration()
    {
        var profile = new ConnectionProfile
        {
            AccessKeyId = "id",
            SecretAccessKey = "secret",
            Region = "",
            Endpoint = "http://localhost:9000"
        };

        using var client = (AmazonS3Client)new S3ClientFactory().Create(profile);

        Assert.Null(client.Config.RegionEndpoint);
        Assert.Equal("", client.Config.AuthenticationRegion);
        Assert.Equal(new Uri(profile.Endpoint), new Uri(client.Config.ServiceURL));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task CreateBucketWithBlankRegionOmitsLocationConstraint(string region)
    {
        var client = new Mock<IAmazonS3>();
        PutBucketRequest? captured = null;
        client.Setup(c => c.PutBucketAsync(It.IsAny<PutBucketRequest>(), It.IsAny<CancellationToken>()))
            .Callback<PutBucketRequest, CancellationToken>((request, _) => captured = request)
            .ReturnsAsync(new PutBucketResponse());
        using var service = new S3Service(client.Object);

        await service.CreateBucketAsync("valid-bucket", region, false);

        Assert.NotNull(captured);
        Assert.True(captured.UseClientRegion);
        Assert.Null(captured.PutBucketConfiguration);
    }

    [Fact]
    public void CustomEndpointSignsWithConfiguredRegionAndPresignsWithItsScheme()
    {
        var profile = new ConnectionProfile
        {
            AccessKeyId = "id",
            SecretAccessKey = "secret",
            Region = "eu-central-1",
            Endpoint = "http://localhost:9000"
        };
        using var client = (AmazonS3Client)new S3ClientFactory().Create(profile);
        using var service = new S3Service(client);

        Assert.Equal("eu-central-1", client.Config.AuthenticationRegion);
        Assert.StartsWith("http://", service.GetPresignedUrl("bucket", "a.txt", TimeSpan.FromMinutes(5)), StringComparison.Ordinal);
    }

    private static string TempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "S3ViewerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class FailingStream : MemoryStream
    {
        private int _reads;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_reads++ == 0)
            {
                buffer.Span[..4].Fill(1);
                return ValueTask.FromResult(4);
            }
            return ValueTask.FromException<int>(new IOException("connection reset"));
        }
    }
}
