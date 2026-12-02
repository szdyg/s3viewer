using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using S3Viewer.Models;
using S3Viewer.Services;
using S3Viewer.ViewModels;

namespace S3Viewer.Views;

public sealed partial class MainWindow : Window
{
    private bool _initialized;

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
        Loaded += MainWindow_Loaded;
        Closed += (_, _) => ViewModel.Dispose();
    }

    private MainViewModel ViewModel => (MainViewModel)DataContext!;

    private async void MainWindow_Loaded(object? sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;
        await ViewModel.InitializeAsync();
    }

    private async void AddConnection_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new ConnectionDialog();
        if (await dialog.ShowDialog<bool>(this))
        {
            await ViewModel.SaveProfileAsync(dialog.Profile);
            await ViewModel.ConnectAsync();
        }
    }

    private async void EditConnection_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedProfile is not { } selected) return;
        var dialog = new ConnectionDialog(selected);
        if (await dialog.ShowDialog<bool>(this))
        {
            await ViewModel.SaveProfileAsync(dialog.Profile, selected);
            await ViewModel.ConnectAsync();
        }
    }

    private async void DeleteConnection_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedProfile is not { } selected) return;
        if (await Confirm("Remove connection", $"Remove '{selected.Name}' from S3 Viewer? No buckets or objects are changed.", "Remove"))
            await ViewModel.DeleteProfileAsync(selected);
    }

    private async void Connect_Click(object? sender, RoutedEventArgs e) => await ViewModel.ConnectAsync();
    private async void ShowBuckets_Click(object? sender, RoutedEventArgs e) => await ViewModel.ShowBucketsAsync();

    private async void Refresh_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBucketView) await ViewModel.RefreshBucketsAsync();
        else await ViewModel.RefreshObjectsAsync();
    }

    private async void CreateBucket_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new InputDialog("Create bucket", "Bucket name", acceptText: "Create bucket");
        if (await dialog.ShowDialog<bool>(this)) await ViewModel.CreateBucketAsync(dialog.Value);
    }

    private async void DeleteBucket_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedBucket is not { } bucket) return;
        if (await Confirm("Delete bucket", $"Permanently delete '{bucket.Name}'? S3 requires the bucket to be empty.", "Delete bucket"))
            await ViewModel.DeleteBucketAsync(bucket);
    }

    private async void Bucket_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ViewModel.SelectedBucket is { } bucket) await ViewModel.OpenBucketAsync(bucket);
    }

    private async void Object_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ViewModel.SelectedObjects.FirstOrDefault() is not { } item) return;
        if (item.IsFolder) await ViewModel.OpenFolderAsync(item);
        else await ShowProperties(item);
    }

    private void Objects_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is DataGrid grid) ViewModel.SetSelection(grid.SelectedItems.Cast<ObjectItem>());
    }

    private async void NewFolder_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new InputDialog("Create new folder", "Folder name", acceptText: "Create folder");
        if (await dialog.ShowDialog<bool>(this)) await ViewModel.CreateFolderAsync(dialog.Value);
    }

    private async void UploadFiles_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true, Title = "Upload files" });
        if (files.Count > 0) ViewModel.UploadFiles(files.Select(file => file.Path.LocalPath).ToList());
    }

    private async void UploadFolder_Click(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false, Title = "Upload folder" });
        if (folders.Count > 0) ViewModel.UploadFolder(folders[0].Path.LocalPath);
    }

    private async void Download_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedObjects.Count == 0) return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false, Title = "Download selected objects" });
        if (folders.Count > 0) ViewModel.DownloadSelection(folders[0].Path.LocalPath);
    }

    private async void DownloadPrefix_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedBucket is null) return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false, Title = "Download entire prefix" });
        if (folders.Count > 0) ViewModel.DownloadBucket(folders[0].Path.LocalPath);
    }

    private async void DeleteObjects_Click(object? sender, RoutedEventArgs e)
    {
        var count = ViewModel.SelectedObjects.Count;
        if (count == 0) return;
        if (await Confirm("Delete objects", $"Permanently delete {count} selected item{(count == 1 ? "" : "s")} and all objects below selected folders?", "Delete"))
            await ViewModel.DeleteSelectionAsync();
    }

    private async void CopyMove_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedBucket is null || ViewModel.SelectedObjects.Count == 0) return;
        var dialog = new CopyDialog(ViewModel.SelectedBucket.Name, ViewModel.CurrentPrefix);
        if (await dialog.ShowDialog<bool>(this))
            ViewModel.CopySelection(dialog.DestinationBucket, dialog.DestinationPrefix, dialog.Move);
    }

    private async void CopyPrefix_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedBucket is null) return;
        var dialog = new CopyDialog(ViewModel.SelectedBucket.Name, ViewModel.CurrentPrefix);
        if (await dialog.ShowDialog<bool>(this))
            ViewModel.CopyPrefix(dialog.DestinationBucket, dialog.DestinationPrefix, dialog.Move);
    }

    private async void Rename_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedObjects.FirstOrDefault() is not { } item) return;
        var dialog = new InputDialog("Rename object", "New name", item.DisplayName.TrimEnd('/'), "Rename");
        if (await dialog.ShowDialog<bool>(this)) await ViewModel.RenameAsync(item, dialog.Value);
    }

    private async void Properties_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedObjects.FirstOrDefault() is { IsFolder: false } item) await ShowProperties(item);
    }

    private async Task ShowProperties(ObjectItem item)
    {
        if (ViewModel.SelectedBucket is null) return;
        var model = new ObjectPropertiesViewModel(ViewModel.Service, ViewModel.SelectedBucket.Name, item.Key);
        var dialog = new ObjectPropertiesDialog(ViewModel.Service, ViewModel.SelectedBucket.Name) { DataContext = model };
        await dialog.LoadAsync();
        await dialog.ShowDialog(this);
        await ViewModel.RefreshObjectsAsync();
    }

    private async void Presign_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var input = new InputDialog("Generate presigned URL", "Lifetime in minutes (1–10080)", "60", "Generate");
            if (!await input.ShowDialog<bool>(this)) return;
            if (!int.TryParse(input.Value, out var minutes) || minutes is < 1 or > 10080) throw new ArgumentException("Lifetime must be between 1 and 10080 minutes.");
            var url = ViewModel.PresignSelection(TimeSpan.FromMinutes(minutes));
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(url);
            await new MessageDialog("Presigned URL copied", url).ShowDialog<bool>(this);
        }
        catch (Exception error) { await ShowError("Generate URL", error); }
    }

    private async void Restore_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var days = new InputDialog("Restore archived objects", "Days the restored copy remains available", "7", "Next");
            if (!await days.ShowDialog<bool>(this)) return;
            var tier = new InputDialog("Restore archived objects", "Retrieval tier: Standard, Expedited, or Bulk", "Standard", "Restore");
            if (!await tier.ShowDialog<bool>(this)) return;
            await ViewModel.RestoreSelectionAsync(int.Parse(days.Value), tier.Value);
        }
        catch (Exception error) { await ShowError("Restore objects", error); }
    }

    private async void OpenFile_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (ViewModel.SelectedBucket is null || ViewModel.SelectedObjects.FirstOrDefault(item => !item.IsFolder) is not { } item) return;
            var directory = Path.Combine(Path.GetTempPath(), "S3Viewer", Guid.NewGuid().ToString("N"));
            var path = S3Path.SafeLocalPath(directory, Path.GetFileName(item.Key));
            await ViewModel.Service.DownloadObjectAsync(ViewModel.SelectedBucket.Name, item.Key, path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception error) { await ShowError("Open object", error); }
    }

    private async void ExportCsv_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedBucket is null) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export object list",
            SuggestedFileName = $"{ViewModel.SelectedBucket.Name}-objects.csv",
            DefaultExtension = "csv"
        });
        if (file is not null) await ViewModel.ExportCsvAsync(file.Path.LocalPath);
    }

    private async void Sync_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedBucket is null || ViewModel.IsBucketView) return;
        var dialog = new SyncDialog(ViewModel.SelectedBucket.Name, ViewModel.CurrentPrefix);
        if (await dialog.ShowDialog<bool>(this) && dialog.Options is not null) ViewModel.Synchronize(dialog.Options);
    }

    private async void BucketConfiguration_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedBucket is null) return;
        var dialog = new BucketConfigurationDialog
        {
            DataContext = new BucketConfigurationViewModel(ViewModel.Service, ViewModel.SelectedBucket.Name)
        };
        await dialog.ShowDialog(this);
    }

    private async void Multipart_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedBucket is null)
        {
            await new MessageDialog("Select a bucket", "Open a bucket before managing its incomplete multipart uploads.").ShowDialog<bool>(this);
            return;
        }
        var dialog = new MultipartDialog(ViewModel.Service, ViewModel.SelectedBucket.Name);
        await dialog.LoadAsync();
        await dialog.ShowDialog(this);
    }

    private async void PreviousPage_Click(object? sender, RoutedEventArgs e) => await ViewModel.PreviousPageAsync();
    private async void NextPage_Click(object? sender, RoutedEventArgs e) => await ViewModel.NextPageAsync();
    private void CancelTransfer_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: TransferItem item }) ViewModel.CancelTransfer(item);
    }

    private void Objects_DragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = ViewModel.SelectedBucket is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private void Objects_Drop(object? sender, DragEventArgs e)
    {
#pragma warning disable CS0618 // Avalonia 11 exposes storage files through IDataObject.
        if (ViewModel.SelectedBucket is null || e.Data.GetFiles() is not { } storageItems) return;
#pragma warning restore CS0618
        var paths = storageItems.Select(item => item.Path.LocalPath).Where(path => !string.IsNullOrWhiteSpace(path)).ToList();
        var files = paths.Where(File.Exists).ToList();
        if (files.Count > 0) ViewModel.UploadFiles(files);
        foreach (var directory in paths.Where(Directory.Exists)) ViewModel.UploadFolder(directory);
    }

    private Task<bool> Confirm(string title, string message, string accept) =>
        new MessageDialog(title, message, true, accept).ShowDialog<bool>(this);

    private Task ShowError(string title, Exception error) =>
        new MessageDialog(title, S3Error.Describe(error)).ShowDialog<bool>(this);
}
