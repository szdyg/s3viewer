using Amazon.S3;
using Amazon.S3.Model;
using Moq;
using S3Viewer.Services;
using Xunit;

namespace S3Viewer.Tests;

public sealed class S3ServiceTests
{
    [Fact]
    public async Task ListObjectsSeparatesFoldersAndOmitsFolderMarker()
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.ListObjectsV2Async(It.IsAny<ListObjectsV2Request>(), default))
            .ReturnsAsync(new ListObjectsV2Response
            {
                CommonPrefixes = ["docs/"],
                S3Objects =
                [
                    new S3Object { Key = "", Size = 0 },
                    new S3Object { Key = "readme.txt", Size = 42, ETag = "\"abc\"" }
                ],
                IsTruncated = false
            });
        using var service = new S3Service(client.Object);

        var page = await service.ListObjectsAsync("bucket");

        Assert.Equal(2, page.Items.Count);
        Assert.True(page.Items[0].IsFolder);
        Assert.Equal("docs", page.Items[0].DisplayName);
        Assert.Equal("readme.txt", page.Items[1].DisplayName);
        Assert.Equal("abc", page.Items[1].ETag);
    }

    [Fact]
    public async Task DeleteWithEmptyPrefixExpandsWholeBucket()
    {
        var client = new Mock<IAmazonS3>();
        DeleteObjectsRequest? captured = null;
        client.Setup(c => c.ListObjectsV2Async(It.IsAny<ListObjectsV2Request>(), default))
            .ReturnsAsync(new ListObjectsV2Response { S3Objects = [new S3Object { Key = "root.txt" }] });
        client.Setup(c => c.DeleteObjectsAsync(It.IsAny<DeleteObjectsRequest>(), default))
            .Callback<DeleteObjectsRequest, CancellationToken>((request, _) => captured = request)
            .ReturnsAsync(new DeleteObjectsResponse { DeleteErrors = [] });
        using var service = new S3Service(client.Object);

        await service.DeleteObjectsAsync("bucket", [""]);

        Assert.NotNull(captured);
        Assert.Equal("root.txt", Assert.Single(captured.Objects).Key);
        client.Verify(c => c.GetObjectMetadataAsync(It.IsAny<GetObjectMetadataRequest>(), default), Times.Never);
    }

    [Fact]
    public async Task MetadataUpdateUsesQuotedEtagAndRestoresAcl()
    {
        var client = new Mock<IAmazonS3>();
        var acl = new S3AccessControlList();
        CopyObjectRequest? copy = null;
        PutACLRequest? putAcl = null;
#pragma warning disable CS0618
        client.Setup(c => c.GetACLAsync(It.IsAny<GetACLRequest>(), default)).ReturnsAsync(new GetACLResponse { AccessControlList = acl });
        client.Setup(c => c.GetObjectMetadataAsync(It.IsAny<GetObjectMetadataRequest>(), default)).ReturnsAsync(new GetObjectMetadataResponse());
        client.Setup(c => c.CopyObjectAsync(It.IsAny<CopyObjectRequest>(), default))
            .Callback<CopyObjectRequest, CancellationToken>((request, _) => copy = request)
            .ReturnsAsync(new CopyObjectResponse());
        client.Setup(c => c.PutACLAsync(It.IsAny<PutACLRequest>(), default))
            .Callback<PutACLRequest, CancellationToken>((request, _) => putAcl = request)
            .ReturnsAsync(new PutACLResponse());
#pragma warning restore CS0618
        using var service = new S3Service(client.Object);
        var metadata = new ObjectMetadataModel("file.txt", 1, "text/plain", "max-age=60", "", "", "", "", "STANDARD", "abc123", null, null, new Dictionary<string, string>());

        await service.UpdateObjectMetadataAsync("bucket", "file.txt", metadata, "abc123");

        Assert.NotNull(copy);
        Assert.Equal("\"abc123\"", copy.ETagToMatch);
        Assert.Equal("max-age=60", copy.Headers.CacheControl);
        Assert.NotNull(putAcl);
        Assert.Same(acl, putAcl.AccessControlList);
    }

    [Fact]
    public async Task SaveVersioningBindsSelectedBucketAndParsesEnums()
    {
        var client = new Mock<IAmazonS3>();
        PutBucketVersioningRequest? captured = null;
        client.Setup(c => c.PutBucketVersioningAsync(It.IsAny<PutBucketVersioningRequest>(), default))
            .Callback<PutBucketVersioningRequest, CancellationToken>((request, _) => captured = request)
            .ReturnsAsync(new PutBucketVersioningResponse());
        using var service = new S3Service(client.Object);

        await service.SaveAdvancedAsync("versioning", "selected-bucket", "", """
        {
          "BucketName": "wrong-bucket",
          "VersioningConfig": { "Status": "Enabled" }
        }
        """);

        Assert.NotNull(captured);
        Assert.Equal("selected-bucket", captured.BucketName);
        Assert.Equal(VersionStatus.Enabled, captured.VersioningConfig.Status);
    }

    [Fact]
    public async Task LoadVersioningPrefillsEditableRequest()
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetBucketVersioningAsync(It.IsAny<GetBucketVersioningRequest>(), default))
            .ReturnsAsync(new GetBucketVersioningResponse { VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Suspended } });
        using var service = new S3Service(client.Object);

        var document = await service.LoadAdvancedAsync("versioning", "bucket");

        Assert.Contains("Suspended", document.RequestJson, StringComparison.Ordinal);
        Assert.Contains("\"BucketName\": \"bucket\"", document.RequestJson, StringComparison.Ordinal);
    }
}
