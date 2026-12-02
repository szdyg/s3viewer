using Avalonia;
using Avalonia.Headless;
using S3Viewer;

[assembly: AvaloniaTestApplication(typeof(S3Viewer.Tests.TestAppBuilder))]

namespace S3Viewer.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
