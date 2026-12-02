using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using S3Viewer.Services;

namespace S3Viewer.Views;

public sealed partial class CopyDialog : Window
{
    public string DestinationBucket { get; private set; } = "";
    public string DestinationPrefix { get; private set; } = "";
    public bool Move { get; private set; }

    public CopyDialog(string currentBucket, string currentPrefix)
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<TextBox>("BucketText")!.Text = currentBucket;
        this.FindControl<TextBox>("PrefixText")!.Text = currentPrefix;
    }

    private void Ok_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            DestinationBucket = this.FindControl<TextBox>("BucketText")!.Text?.Trim() ?? "";
            DestinationPrefix = S3Path.NormalizePrefix(this.FindControl<TextBox>("PrefixText")!.Text);
            Move = this.FindControl<CheckBox>("MoveCheck")!.IsChecked == true;
            if (string.IsNullOrWhiteSpace(DestinationBucket)) throw new ArgumentException(Localization.Get("Dialog.DestinationRequired"));
            Close(true);
        }
        catch (Exception error) { this.FindControl<TextBlock>("ErrorText")!.Text = error.Message; }
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
