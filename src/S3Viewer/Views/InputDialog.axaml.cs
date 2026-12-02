using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using S3Viewer.Services;

namespace S3Viewer.Views;

public sealed partial class InputDialog : Window
{
    public string Value { get; private set; } = "";
    public bool Accepted { get; private set; }

    public InputDialog() => AvaloniaXamlLoader.Load(this);

    public InputDialog(string title, string label, string value = "", string? acceptText = null) : this()
    {
        Title = title;
        this.FindControl<TextBlock>("CaptionText")!.Text = title;
        this.FindControl<TextBlock>("LabelText")!.Text = label;
        this.FindControl<TextBox>("InputText")!.Text = value;
        this.FindControl<Button>("OkButton")!.Content = acceptText ?? Localization.Get("Dialog.OK");
    }

    private void Ok_Click(object? sender, RoutedEventArgs e)
    {
        Value = this.FindControl<TextBox>("InputText")!.Text?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(Value))
        {
            this.FindControl<TextBlock>("ErrorText")!.Text = Localization.Get("Dialog.ValueRequired");
            return;
        }
        Accepted = true;
        Close(true);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
