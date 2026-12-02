using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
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
    public void MainWindowRendersPopulatedReferenceLayout()
    {
        if (Environment.GetEnvironmentVariable("S3VIEWER_SCREENSHOT") is not { Length: > 0 } path) return;
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var store = new ProfileStore(Path.Combine(directory, "connections.json"));
        var model = new MainViewModel(store, new S3ClientFactory(),
            new AppSettingsStore(Path.Combine(directory, "settings.json")));
        model.Profiles.Add(new Models.ConnectionProfile { Name = "Production S3", Provider = "Amazon S3", Region = "us-east-1" });
        model.SelectedProfile = model.Profiles[0];
        model.ProviderLabel = "Amazon S3 · us-east-1";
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
