using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace S3Viewer.Views;

public sealed partial class MessageDialog : Window
{
    public MessageDialog() => AvaloniaXamlLoader.Load(this);

    public MessageDialog(string title, string message, bool confirmation = false, string acceptText = "OK") : this()
    {
        Title = title;
        this.FindControl<TextBlock>("CaptionText")!.Text = title;
        this.FindControl<TextBlock>("MessageText")!.Text = message;
        this.FindControl<Button>("CancelButton")!.IsVisible = confirmation;
        this.FindControl<Button>("OkButton")!.Content = acceptText;
    }

    private void Ok_Click(object? sender, RoutedEventArgs e) => Close(true);
    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
