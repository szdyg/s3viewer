using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using S3Viewer.Models;
using S3Viewer.Services;

namespace S3Viewer.Views;

public sealed partial class SyncDialog : Window
{
    private readonly string _bucket;
    private readonly string _prefix;
    public SyncOptions? Options { get; private set; }

    public SyncDialog(string bucket, string prefix)
    {
        AvaloniaXamlLoader.Load(this);
        _bucket = bucket;
        _prefix = prefix;
        this.FindControl<ComboBox>("DirectionCombo")!.SelectedIndex = 0;
    }

    private async void Browse_Click(object? sender, RoutedEventArgs e)
    {
        var result = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false });
        if (result.Count > 0 && result[0].TryGetLocalPath() is { } path)
            this.FindControl<TextBox>("DirectoryText")!.Text = path;
    }

    private void Ok_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var directory = this.FindControl<TextBox>("DirectoryText")!.Text?.Trim() ?? "";
            if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(Localization.Get("Dialog.ExistingDirectoryRequired"));
            var direction = Enum.Parse<SyncDirection>((this.FindControl<ComboBox>("DirectionCombo")!.SelectedItem as ComboBoxItem)!.Tag!.ToString()!);
            Options = new SyncOptions(directory, _bucket, _prefix, direction,
                this.FindControl<CheckBox>("DeleteCheck")!.IsChecked == true,
                this.FindControl<CheckBox>("ChecksumCheck")!.IsChecked == true);
            Close(true);
        }
        catch (Exception error) { this.FindControl<TextBlock>("ErrorText")!.Text = error.Message; }
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
