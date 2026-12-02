using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace S3Viewer.Views;

public sealed partial class InputDialog : Window
{
    public string Value { get; private set; } = "";
    public bool Accepted { get; private set; }

    public InputDialog() => AvaloniaXamlLoader.Load(this);

    public InputDialog(string title, string label, string value = "", string acceptText = "OK") : this()
    {
        Title = title;
        this.FindControl<TextBlock>("CaptionText")!.Text = title;
        this.FindControl<TextBlock>("LabelText")!.Text = label;
        this.FindControl<TextBox>("InputText")!.Text = value;
        this.FindControl<Button>("OkButton")!.Content = acceptText;
    }

    private void Ok_Click(object? sender, RoutedEventArgs e)
    {
        Value = this.FindControl<TextBox>("InputText")!.Text?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(Value))
        {
            this.FindControl<TextBlock>("ErrorText")!.Text = "A value is required.";
            return;
        }
        Accepted = true;
        Close(true);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
