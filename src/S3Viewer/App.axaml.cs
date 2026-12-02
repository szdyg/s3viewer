using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using S3Viewer.Services;
using S3Viewer.ViewModels;
using S3Viewer.Views;

namespace S3Viewer;

public sealed partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Localization.Initialize();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var profiles = new ProfileStore();
            var factory = new S3ClientFactory();
            desktop.MainWindow = new MainWindow
            {
                DataContext = new MainViewModel(profiles, factory)
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
