using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using S3Viewer.Services;
using S3Viewer.ViewModels;

namespace S3Viewer.Views;

public sealed partial class ObjectPropertiesDialog : Window
{
    private readonly S3Service _service;
    private readonly string _bucket;

    public ObjectPropertiesDialog(S3Service service, string bucket)
    {
        AvaloniaXamlLoader.Load(this);
        _service = service;
        _bucket = bucket;
    }
    private ObjectPropertiesViewModel ViewModel => (ObjectPropertiesViewModel)DataContext!;

    public async Task LoadAsync() => await ViewModel.LoadAsync();
    private async void SaveMetadata_Click(object? sender, RoutedEventArgs e) => await ViewModel.SaveMetadataAsync();
    private async void SaveTags_Click(object? sender, RoutedEventArgs e) => await ViewModel.SaveTagsAsync();
    private async void SaveAcl_Click(object? sender, RoutedEventArgs e) => await ViewModel.SaveAclAsync();
    private async void SaveLock_Click(object? sender, RoutedEventArgs e) => await ViewModel.SaveLockAsync();

    private async void RestoreVersion_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedVersion is { } version) await ViewModel.RestoreVersionAsync(version);
    }

    private async void DownloadVersion_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedVersion is not { } version) return;
        var files = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Localization.Get("Dialog.DownloadObjectVersion"),
            SuggestedFileName = Path.GetFileName(version.Key)
        });
        if (files?.TryGetLocalPath() is not { } path) return;
        try { await _service.DownloadObjectAsync(_bucket, version.Key, path, version.VersionId); }
        catch (Exception error) { await new MessageDialog(Localization.Get("Dialog.DownloadFailed"), S3Error.Describe(error)).ShowDialog<bool>(this); }
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}
