using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using S3Viewer.Views;
using Xunit;

namespace S3Viewer.Tests;

public sealed class LayoutAlignmentTests
{
    [AvaloniaFact]
    public void MainToolbarUsesOneAlignedButtonRow()
    {
        var window = new MainWindow { DataContext = new ViewModels.MainViewModel(
            new Services.ProfileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "connections.json")),
            new Services.S3ClientFactory(), new Services.AppSettingsStore(Path.Combine(
                Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json"))) };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var filter = Required<TextBox>(window, "BucketFilterBox");
        var refresh = Required<Button>(window, "RefreshButton");
        var create = Required<Button>(window, "CreateBucketButton");
        var delete = Required<Button>(window, "DeleteBucketButton");
        Assert.Equal(36, filter.Bounds.Height, 0.5);
        Assert.Equal(Top(window, refresh), Top(window, create), 0.5);
        Assert.Equal(Top(window, create), Top(window, delete), 0.5);
        Assert.Equal(refresh.Bounds.Height, create.Bounds.Height, 0.5);
        Assert.Equal(create.Bounds.Height, delete.Bounds.Height, 0.5);
        window.Close();
    }

    [AvaloniaFact]
    public void ConnectionInputsShareColumnsAndFooterBaseline()
    {
        var window = new ConnectionDialog();
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var name = Required<TextBox>(window, "NameText");
        var region = Required<TextBox>(window, "RegionText");
        var endpoint = Required<TextBox>(window, "EndpointText");
        var save = Required<Button>(window, "SaveButton");
        var cancel = Required<Button>(window, "CancelButton");
        var test = Required<Button>(window, "TestConnectionButton");
        Assert.Null(window.FindControl<ComboBox>("ProviderCombo"));
        Assert.Equal("", region.Text);
        Assert.Equal(Left(window, name), Left(window, region), 0.5);
        Assert.Equal(Left(window, name), Left(window, endpoint), 0.5);
        Assert.Equal(name.Bounds.Height, region.Bounds.Height, 0.5);
        Assert.Equal(Top(window, save), Top(window, cancel), 0.5);
        Assert.Equal(Top(window, save), Top(window, test), 0.5);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ConnectionDialogAllowsBlankRegion()
    {
        var owner = new Window();
        owner.Show();
        var dialog = new ConnectionDialog();
        var result = dialog.ShowDialog<bool>(owner);
        try
        {
            dialog.FindControl<TextBox>("RegionText")!.Text = " ";
            dialog.FindControl<TextBox>("AccessKeyText")!.Text = "id";
            dialog.FindControl<TextBox>("SecretKeyText")!.Text = "secret";
            dialog.FindControl<Button>("SaveButton")!.RaiseEvent(
                new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

            Assert.True(result.IsCompleted);
            Assert.True(await result);
            Assert.Equal("", dialog.Profile.Region);
        }
        finally
        {
            if (dialog.IsVisible) dialog.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void DataGridCreatedColumnUsesLeftCellAlignment()
    {
        var model = new ViewModels.MainViewModel(
            new Services.ProfileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "connections.json")),
            new Services.S3ClientFactory(), new Services.AppSettingsStore(Path.Combine(
                Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json")));
        model.Buckets.Add(new Models.BucketItem("application-assets", DateTimeOffset.Now));
        var window = new MainWindow { DataContext = model };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var text = window.GetVisualDescendants().OfType<TextBlock>()
            .First(item => item.Name == "CellTextBlock" && item.Text == model.Buckets[0].CreatedText);
        var cell = text.GetVisualAncestors().OfType<DataGridCell>().First();
        var presenter = text.GetVisualAncestors().OfType<ContentPresenter>().First();
        Assert.True(text.FlowDirection == FlowDirection.LeftToRight && text.HorizontalAlignment == HorizontalAlignment.Left && text.TextAlignment == TextAlignment.Left && presenter.HorizontalAlignment == HorizontalAlignment.Stretch && cell.HorizontalContentAlignment == HorizontalAlignment.Stretch && cell.HorizontalAlignment == HorizontalAlignment.Stretch,
            $"Text={text.HorizontalAlignment}, presenter={presenter.HorizontalAlignment}, cell={cell.HorizontalContentAlignment}, theme={text.Theme is not null}");
        window.Close();
    }

    private static T Required<T>(Window window, string name) where T : Control =>
        window.FindControl<T>(name) ?? throw new Xunit.Sdk.XunitException($"Control '{name}' was not found.");

    private static double Left(Window window, Control control) =>
        control.TranslatePoint(new Point(0, 0), window)?.X ?? throw new Xunit.Sdk.XunitException("Control is not attached.");

    private static double Top(Window window, Control control) =>
        control.TranslatePoint(new Point(0, 0), window)?.Y ?? throw new Xunit.Sdk.XunitException("Control is not attached.");
}
