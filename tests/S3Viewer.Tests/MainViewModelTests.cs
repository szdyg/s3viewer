using Amazon.S3;
using Amazon.S3.Model;
using Avalonia.Headless.XUnit;
using Moq;
using S3Viewer.Models;
using S3Viewer.Services;
using S3Viewer.ViewModels;
using Xunit;

namespace S3Viewer.Tests;

public sealed class MainViewModelTests
{
    [AvaloniaFact]
    public async Task FailedReconnectClearsPreviousConnectionInsteadOfKeepingDisposedService()
    {
        var client = BucketClient("old-bucket");
        var factory = new Mock<IS3ClientFactory>();
        factory.SetupSequence(f => f.Create(It.IsAny<ConnectionProfile>()))
            .Returns(client.Object)
            .Throws(new ArgumentException("bad profile"));
        var model = CreateModel(factory.Object);
        model.Profiles.Add(new ConnectionProfile { Name = "first" });
        model.Profiles.Add(new ConnectionProfile { Name = "second" });
        model.SelectedProfile = model.Profiles[0];
        await model.ConnectAsync();
        Assert.Single(model.Buckets);

        model.SelectedProfile = model.Profiles[1];
        await model.ConnectAsync();

        Assert.Equal("bad profile", model.Error);
        Assert.Empty(model.Buckets);
        Assert.Null(model.ConnectedProfile);
        Assert.Throws<InvalidOperationException>(() => model.Service);
        client.Verify(c => c.Dispose(), Times.Once);
    }

    [AvaloniaFact]
    public async Task BlankRegionConnectionKeepsRegionLabelEmpty()
    {
        var factory = new Mock<IS3ClientFactory>();
        factory.Setup(f => f.Create(It.IsAny<ConnectionProfile>())).Returns(BucketClient("bucket").Object);
        var model = CreateModel(factory.Object);
        model.Profiles.Add(new ConnectionProfile { Name = "compatible", Region = "" });
        model.SelectedProfile = model.Profiles[0];

        await model.ConnectAsync();

        Assert.Equal("", model.RegionLabel);
    }

    [AvaloniaFact]
    public async Task DeletingSelectedButUnconnectedProfileKeepsLiveConnection()
    {
        var client = BucketClient("bucket");
        var factory = new Mock<IS3ClientFactory>();
        factory.Setup(f => f.Create(It.IsAny<ConnectionProfile>())).Returns(client.Object);
        var model = CreateModel(factory.Object);
        model.Profiles.Add(new ConnectionProfile { Name = "connected" });
        model.Profiles.Add(new ConnectionProfile { Name = "other" });
        model.SelectedProfile = model.Profiles[0];
        await model.ConnectAsync();

        model.SelectedProfile = model.Profiles[1];
        await model.DeleteProfileAsync(model.Profiles[1]);

        Assert.Same(model.Profiles[0], model.ConnectedProfile);
        Assert.NotNull(model.Service);
        client.Verify(c => c.Dispose(), Times.Never);
    }

    [AvaloniaFact]
    public async Task DeletingProfileRemovesItsStoredSecrets()
    {
        var directory = Path.Combine(Path.GetTempPath(), "S3ViewerTests", Guid.NewGuid().ToString("N"));
        var protector = new TestSecretProtector();
        var model = new MainViewModel(new ProfileStore(Path.Combine(directory, "connections.json"), protector),
            new Mock<IS3ClientFactory>().Object, new AppSettingsStore(Path.Combine(directory, "settings.json")));
        var profile = new ConnectionProfile { Name = "created now", SecretAccessKey = "secret", SessionToken = "token" };
        await model.SaveProfileAsync(profile);

        await model.DeleteProfileAsync(profile);

        Assert.Empty(model.Profiles);
        Assert.Equal(2, protector.DeletedValues.Count);
        Assert.DoesNotContain("", protector.DeletedValues);
    }

    [AvaloniaFact]
    public async Task NavigationWhileBusyDoesNotSwitchLocation()
    {
        var client = BucketClient("bucket");
        var factory = new Mock<IS3ClientFactory>();
        factory.Setup(f => f.Create(It.IsAny<ConnectionProfile>())).Returns(client.Object);
        var model = CreateModel(factory.Object);
        model.Profiles.Add(new ConnectionProfile { Name = "p" });
        model.SelectedProfile = model.Profiles[0];
        await model.ConnectAsync();

        model.IsBusy = true;
        await model.OpenBucketAsync(model.Buckets[0]);

        Assert.True(model.IsBucketView);
        client.Verify(c => c.ListObjectsV2Async(It.IsAny<ListObjectsV2Request>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [AvaloniaFact]
    public async Task FailedPreviousPageKeepsPagingHistory()
    {
        var client = BucketClient("bucket");
        var failPrevious = false;
        client.Setup(c => c.ListObjectsV2Async(It.IsAny<ListObjectsV2Request>(), It.IsAny<CancellationToken>()))
            .Returns<ListObjectsV2Request, CancellationToken>((request, _) =>
            {
                if (request.ContinuationToken is null && failPrevious) throw new AmazonS3Exception("offline");
                return Task.FromResult(new ListObjectsV2Response
                {
                    S3Objects = [new S3Object { Key = request.ContinuationToken ?? "first" }],
                    IsTruncated = request.ContinuationToken is null,
                    NextContinuationToken = request.ContinuationToken is null ? "page-2" : null
                });
            });
        var factory = new Mock<IS3ClientFactory>();
        factory.Setup(f => f.Create(It.IsAny<ConnectionProfile>())).Returns(client.Object);
        var model = CreateModel(factory.Object);
        model.Profiles.Add(new ConnectionProfile { Name = "p" });
        model.SelectedProfile = model.Profiles[0];
        await model.ConnectAsync();
        await model.OpenBucketAsync(model.Buckets[0]);
        await model.NextPageAsync();
        Assert.True(model.CanGoPreviousPage);

        failPrevious = true;
        await model.PreviousPageAsync();
        Assert.True(model.CanGoPreviousPage);
        Assert.Equal("page-2", model.Objects.Single().Key);

        failPrevious = false;
        await model.PreviousPageAsync();
        Assert.False(model.CanGoPreviousPage);
        Assert.Equal("first", model.Objects.Single().Key);
    }

    [AvaloniaFact]
    public void FaultedTransferHidesCancelAction()
    {
        var item = new TransferItem { Id = "1", Title = "t", Direction = "d" };
        Assert.True(item.IsRunning);

        item.IsFaulted = true;

        Assert.False(item.IsRunning);
    }

    private static Mock<IAmazonS3> BucketClient(string bucket)
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.ListBucketsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListBucketsResponse { Buckets = [new S3Bucket { BucketName = bucket }] });
        return client;
    }

    private static MainViewModel CreateModel(IS3ClientFactory factory)
    {
        var directory = Path.Combine(Path.GetTempPath(), "S3ViewerTests", Guid.NewGuid().ToString("N"));
        return new MainViewModel(new ProfileStore(Path.Combine(directory, "connections.json")), factory,
            new AppSettingsStore(Path.Combine(directory, "settings.json")));
    }
}
