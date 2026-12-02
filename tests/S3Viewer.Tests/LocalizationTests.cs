using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using S3Viewer.Services;
using S3Viewer.ViewModels;
using S3Viewer.Views;
using Xunit;

namespace S3Viewer.Tests;

public sealed class LocalizationTests
{
    [AvaloniaFact]
    public async Task ChineseSelectionUpdatesMainWindowAndRoundTripsSetting()
    {
        Localization.SetLanguage(Localization.English);
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var settingsPath = Path.Combine(directory, "settings.json");
        var settings = new AppSettingsStore(settingsPath);
        var model = CreateModel(directory, settings);
        var window = new MainWindow { DataContext = model };
        try
        {
            window.Show();
            await WaitUntil(() => model.IsLanguageReady);
            var selector = window.FindControl<ComboBox>("LanguageSelector")!;
            selector.SelectedItem = Localization.Languages.Single(language => language.Code == Localization.Chinese);
            await WaitUntil(() => Localization.CurrentLanguage == Localization.Chinese && File.Exists(settingsPath));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("存储桶", model.PageTitle);
            Assert.Equal("筛选当前视图…", window.FindControl<TextBox>("GlobalFilterBox")!.Watermark);
            Assert.Equal(Localization.Chinese, (await settings.LoadAsync()).Language);

            var restored = CreateModel(directory, settings);
            await restored.InitializeAsync();
            Assert.Equal(Localization.Chinese, restored.SelectedLanguage.Code);
            Assert.Equal("存储桶", restored.PageTitle);
            restored.Dispose();
        }
        finally
        {
            window.Close();
            Localization.SetLanguage(Localization.English);
        }
    }

    private static MainViewModel CreateModel(string directory, AppSettingsStore settings) => new(
        new ProfileStore(Path.Combine(directory, "connections.json")), new S3ClientFactory(), settings);

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 100 && !condition(); attempt++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition());
    }
}
