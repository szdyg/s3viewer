using Amazon.S3;
using Amazon.S3.Model;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Moq;
using S3Viewer.Models;
using S3Viewer.Services;
using S3Viewer.ViewModels;
using S3Viewer.Views;
using Xunit;

namespace S3Viewer.Tests;

public sealed class MainWindowTests
{
    [AvaloniaFact]
    public void MainWindowLoadsRealXamlAndBrowserControls()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "connections.json");
        var model = new MainViewModel(new ProfileStore(path), new S3ClientFactory(),
            new AppSettingsStore(Path.Combine(Path.GetDirectoryName(path)!, "settings.json")));
        var window = new MainWindow { DataContext = model };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(window.FindControl<DataGrid>("BucketsGrid"));
        Assert.NotNull(window.FindControl<DataGrid>("ObjectsGrid"));
        Assert.Equal("Buckets", model.PageTitle);
        Assert.Empty(model.Profiles);
        window.Close();
    }

    [AvaloniaFact]
    public void DownloadFolderWithRelativeUriDoesNotStartTransfer()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var model = new MainViewModel(new ProfileStore(Path.Combine(directory, "connections.json")),
            new S3ClientFactory(), new AppSettingsStore(Path.Combine(directory, "settings.json")));
        model.SelectedBucket = new BucketItem("bucket", DateTimeOffset.Now);
        model.SelectedObjects.Add(new ObjectItem { Key = "file.txt", DisplayName = "file.txt" });
        var folder = new Mock<IStorageFolder>();
        folder.SetupGet(item => item.Path).Returns(new Uri("downloads", UriKind.Relative));
        var window = new MainWindow { DataContext = model };
        try
        {
            window.DownloadSelectionTo(folder.Object);

            Assert.Empty(model.Transfers);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void RightTappingFileSelectsItForPropertiesMenu()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var model = new MainViewModel(new ProfileStore(Path.Combine(directory, "connections.json")),
            new S3ClientFactory(), new AppSettingsStore(Path.Combine(directory, "settings.json")));
        var item = new ObjectItem { Key = "file.txt", DisplayName = "file.txt" };
        model.IsBucketView = false;
        model.Objects.Add(item);
        var window = new MainWindow { DataContext = model };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var grid = window.FindControl<DataGrid>("ObjectsGrid")!;
            var row = window.GetVisualDescendants().OfType<DataGridRow>()
                .Single(candidate => ReferenceEquals(candidate.DataContext, item));

            var point = row.TranslatePoint(new Avalonia.Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Right);
            window.MouseUp(point, MouseButton.Right);
            Dispatcher.UIThread.RunJobs();

            Assert.Same(item, Assert.Single(model.SelectedObjects));
            Assert.True(grid.ContextMenu!.IsOpen);
            var menuItems = grid.ContextMenu.Items.Cast<object>().Cast<MenuItem>().ToArray();
            Assert.Equal([
                "Properties", "Rename", "Copy or move to…", "Copy or move entire prefix…",
                "Generate presigned URL", "Open in default application", "Restore from archive",
                "Download entire prefix", "Export object list as CSV"
            ], menuItems.Select(item => item.Header).ToArray());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ParentFolderButtonNavigatesUpAndHidesAtBucketRoot()
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.ListBucketsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListBucketsResponse { Buckets = [new S3Bucket { BucketName = "bucket" }] });
        client.Setup(c => c.ListObjectsV2Async(It.IsAny<ListObjectsV2Request>(), It.IsAny<CancellationToken>()))
            .Returns<ListObjectsV2Request, CancellationToken>((request, _) => Task.FromResult(new ListObjectsV2Response
            {
                CommonPrefixes = request.Prefix switch
                {
                    "" => ["a/"],
                    "a/" => ["a/b/"],
                    _ => []
                }
            }));
        var factory = new Mock<IS3ClientFactory>();
        factory.Setup(f => f.Create(It.IsAny<ConnectionProfile>())).Returns(client.Object);
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var model = new MainViewModel(new ProfileStore(Path.Combine(directory, "connections.json")), factory.Object,
            new AppSettingsStore(Path.Combine(directory, "settings.json")));
        var window = new MainWindow { DataContext = model };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            model.Profiles.Add(new ConnectionProfile { Name = "profile" });
            model.SelectedProfile = model.Profiles[0];
            await model.ConnectAsync();
            await model.OpenBucketAsync(model.Buckets[0]);
            await model.OpenFolderAsync(model.Objects.Single());
            await model.OpenFolderAsync(model.Objects.Single());
            var button = window.FindControl<Button>("GoUpButton")!;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("a/b/", model.CurrentPrefix);
            Assert.True(button.IsVisible);

            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("a/", model.CurrentPrefix);
            Assert.True(button.IsVisible);

            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("", model.CurrentPrefix);
            Assert.False(model.CanGoUp);
            Assert.False(button.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void MainWindowRendersPopulatedReferenceLayout()
    {
        if (Environment.GetEnvironmentVariable("S3VIEWER_SCREENSHOT") is not { Length: > 0 } path) return;
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var store = new ProfileStore(Path.Combine(directory, "connections.json"));
        var model = new MainViewModel(store, new S3ClientFactory(),
            new AppSettingsStore(Path.Combine(directory, "settings.json")));
        model.Profiles.Add(new Models.ConnectionProfile { Name = "Production S3", Region = "us-east-1" });
        model.SelectedProfile = model.Profiles[0];
        model.RegionLabel = "us-east-1";
        model.Buckets.Add(new Models.BucketItem("application-assets", DateTimeOffset.Now.AddDays(-120)));
        model.Buckets.Add(new Models.BucketItem("audit-archive", DateTimeOffset.Now.AddDays(-40)));
        model.Buckets.Add(new Models.BucketItem("public-site", DateTimeOffset.Now.AddDays(-8)));
        model.Status = "Connected to Production S3.";
        var allBuckets = (System.Collections.Generic.List<Models.BucketItem>)typeof(MainViewModel)
            .GetField("_allBuckets", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(model)!;
        allBuckets.AddRange(model.Buckets);
        var window = new MainWindow { DataContext = model };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        frame.Save(path);
        Assert.True(File.Exists(path));
        window.Close();
    }
}
