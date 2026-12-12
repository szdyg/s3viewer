using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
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
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty) UpdateWindowState();
        };
        UpdateWindowState();
    }

    private MainViewModel ViewModel => (MainViewModel)DataContext!;

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || IsTitleBarInteraction(e.Source)) return;
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            e.Handled = true;
            return;
        }
        if (WindowState != WindowState.Maximized) BeginMoveDrag(e);
    }

    private static bool IsTitleBarInteraction(object? source) =>
        source is Visual visual && visual.GetSelfAndVisualAncestors()
            .Any(ancestor => ancestor is Button or TextBox or ComboBox);

    private void MinimizeWindow_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaximizeWindow_Click(object? sender, RoutedEventArgs e) => ToggleMaximize();

    private void CloseWindow_Click(object? sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void UpdateWindowState()
    {
        var maximized = WindowState == WindowState.Maximized;
        this.FindControl<Button>("MaximizeWindowButton")!.IsVisible = !maximized;
        this.FindControl<Button>("RestoreWindowButton")!.IsVisible = maximized;
    }

    private async void MainWindow_Loaded(object? sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;
        await ViewModel.InitializeAsync();
    }

    private async void Language_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: LanguageOption language })
            await ViewModel.ChangeLanguageAsync(language);
    }

    private async void AddConnection_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new ConnectionDialog();
        if (!await dialog.ShowDialog<bool>(this)) return;
        try { await ViewModel.SaveProfileAsync(dialog.Profile); }
        catch (Exception error)
        {
            await ShowError(Localization.Get("Main.AddConnection"), error);
            return;
        }
        await ViewModel.ConnectAsync();
    }

    private async void EditConnection_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedProfile is not { } selected) return;
        var dialog = new ConnectionDialog(selected);
        if (!await dialog.ShowDialog<bool>(this)) return;
        try { await ViewModel.SaveProfileAsync(dialog.Profile, selected); }
        catch (Exception error)
        {
            await ShowError(Localization.Get("Dialog.EditConnection"), error);
            return;
        }
        await ViewModel.ConnectAsync();
    }

    private async void DeleteConnection_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedProfile is not { } selected) return;
        if (await Confirm(Localization.Get("Main.RemoveConnection"),
            Localization.Format("MainPrompt.RemoveConnectionMessage", selected.Name),
            Localization.Get("MainPrompt.Remove")))
        {
            try { await ViewModel.DeleteProfileAsync(selected); }
            catch (Exception error) { await ShowError(Localization.Get("Main.RemoveConnection"), error); }
        }
    }

    private async void Connect_Click(object? sender, RoutedEventArgs e) => await ViewModel.ConnectAsync();
    private async void ShowBuckets_Click(object? sender, RoutedEventArgs e) => await ViewModel.ShowBucketsAsync();
    private async void GoUp_Click(object? sender, RoutedEventArgs e) => await ViewModel.GoUpAsync();

    private async void Refresh_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.IsBucketView) await ViewModel.RefreshBucketsAsync();
        else await ViewModel.RefreshObjectsAsync();
    }

    private async void CreateBucket_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new InputDialog(Localization.Get("Main.CreateBucket"), Localization.Get("MainPrompt.BucketName"),
            acceptText: Localization.Get("Main.CreateBucket"));
        if (await dialog.ShowDialog<bool>(this)) await ViewModel.CreateBucketAsync(dialog.Value);
    }

    private async void DeleteBucket_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedBucket is not { } bucket) return;
        if (await Confirm(Localization.Get("MainPrompt.DeleteBucket"),
            Localization.Format("MainPrompt.DeleteBucketMessage", bucket.Name),
            Localization.Get("MainPrompt.DeleteBucket")))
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

    private void Objects_ContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not DataGrid grid || e.Source is not Visual source) return;
        var row = source as DataGridRow ?? source.FindAncestorOfType<DataGridRow>();
        if (row?.DataContext is ObjectItem item) grid.SelectedItem = item;
    }

    private async void NewFolder_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new InputDialog(Localization.Get("MainPrompt.CreateFolderTitle"), Localization.Get("MainPrompt.FolderName"),
            acceptText: Localization.Get("MainPrompt.CreateFolder"));
        if (await dialog.ShowDialog<bool>(this)) await ViewModel.CreateFolderAsync(dialog.Value);
    }

    private async void UploadFiles_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true, Title = Localization.Get("MainPrompt.UploadFiles") });
        var paths = files.Select(file => file.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0) ViewModel.UploadFiles(paths);
    }

    private async void UploadFolder_Click(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false, Title = Localization.Get("Main.UploadFolder") });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path) ViewModel.UploadFolder(path);
    }

    private async void Download_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedObjects.Count == 0) return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false, Title = Localization.Get("MainPrompt.DownloadSelection") });
        if (folders.Count > 0) DownloadSelectionTo(folders[0]);
    }

    internal void DownloadSelectionTo(IStorageFolder folder)
    {
        if (folder.TryGetLocalPath() is { } destination) ViewModel.DownloadSelection(destination);
    }

    private async void DownloadPrefix_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedBucket is null) return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false, Title = Localization.Get("Main.DownloadPrefix") });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } destination) ViewModel.DownloadBucket(destination);
    }

    private async void DeleteObjects_Click(object? sender, RoutedEventArgs e)
    {
        var count = ViewModel.SelectedObjects.Count;
        if (count == 0) return;
        if (await Confirm(Localization.Get("MainPrompt.DeleteObjects"),
            Localization.Format("MainPrompt.DeleteObjectsMessage", count), Localization.Get("MainPrompt.Delete")))
            await ViewModel.DeleteSelectionAsync();
    }

    private async void CopyMove_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedBucket is null || ViewModel.SelectedObjects.Count == 0) return;
        var dialog = new CopyDialog(ViewModel.SelectedBucket.Name, ViewModel.CurrentPrefix);
        if (!await dialog.ShowDialog<bool>(this)) return;
        if (dialog.Move && !await Confirm(Localization.Get("MainPrompt.MoveTitle"),
                Localization.Format("MainPrompt.MoveSelectionMessage", ViewModel.SelectedObjects.Count,
                    $"{dialog.DestinationBucket}/{dialog.DestinationPrefix}"),
                Localization.Get("Transfer.Move")))
            return;
        ViewModel.CopySelection(dialog.DestinationBucket, dialog.DestinationPrefix, dialog.Move);
    }

    private async void CopyPrefix_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedBucket is null) return;
        var dialog = new CopyDialog(ViewModel.SelectedBucket.Name, ViewModel.CurrentPrefix);
        if (!await dialog.ShowDialog<bool>(this)) return;
        if (dialog.Move && !await Confirm(Localization.Get("MainPrompt.MoveTitle"),
                Localization.Format("MainPrompt.MovePrefixMessage",
                    $"{ViewModel.SelectedBucket.Name}/{ViewModel.CurrentPrefix}",
                    $"{dialog.DestinationBucket}/{dialog.DestinationPrefix}"),
                Localization.Get("Transfer.Move")))
            return;
        ViewModel.CopyPrefix(dialog.DestinationBucket, dialog.DestinationPrefix, dialog.Move);
    }

    private async void Rename_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedObjects.FirstOrDefault() is not { } item) return;
        var dialog = new InputDialog(Localization.Get("MainPrompt.RenameObject"), Localization.Get("MainPrompt.NewName"),
            item.DisplayName.TrimEnd('/'), Localization.Get("Main.Rename"));
        if (await dialog.ShowDialog<bool>(this)) await ViewModel.RenameAsync(item, dialog.Value);
    }

    private async void Properties_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedObjects.FirstOrDefault() is { IsFolder: false } item) await ShowProperties(item);
    }

    private async Task ShowProperties(ObjectItem item)
    {
        if (ViewModel.SelectedBucket is null || ViewModel.ConnectedProfile is null) return;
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
            var input = new InputDialog(Localization.Get("Main.GeneratePresignedUrl"), Localization.Get("MainPrompt.UrlLifetime"),
                "60", Localization.Get("MainPrompt.Generate"));
            if (!await input.ShowDialog<bool>(this)) return;
            if (!int.TryParse(input.Value, out var minutes) || minutes is < 1 or > 10080)
                throw new ArgumentException(Localization.Get("MainPrompt.UrlLifetimeInvalid"));
            var url = ViewModel.PresignSelection(TimeSpan.FromMinutes(minutes));
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(url);
            await new MessageDialog(Localization.Get("MainPrompt.UrlCopied"), url).ShowDialog<bool>(this);
        }
        catch (Exception error) { await ShowError(Localization.Get("MainPrompt.GenerateUrl"), error); }
    }

    private async void Restore_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var days = new InputDialog(Localization.Get("MainPrompt.RestoreObjects"), Localization.Get("MainPrompt.RestoreDays"),
                "7", Localization.Get("Main.Next"));
            if (!await days.ShowDialog<bool>(this)) return;
            var tier = new InputDialog(Localization.Get("MainPrompt.RestoreObjects"), Localization.Get("MainPrompt.RetrievalTier"),
                "Standard", Localization.Get("MainPrompt.Restore"));
            if (!await tier.ShowDialog<bool>(this)) return;
            await ViewModel.RestoreSelectionAsync(int.Parse(days.Value), tier.Value);
        }
        catch (Exception error) { await ShowError(Localization.Get("MainPrompt.RestoreObjects"), error); }
    }

    private async void OpenFile_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (ViewModel.SelectedBucket is null || ViewModel.SelectedObjects.FirstOrDefault(item => !item.IsFolder) is not { } item) return;
            var name = Path.GetFileName(item.Key);
            // The shell runs executables and scripts instead of displaying them, and bucket content
            // may come from anyone with write access.
            if (LocalFileSafety.MayExecute(name) && !await Confirm(Localization.Get("MainPrompt.OpenExecutableTitle"),
                    Localization.Format("MainPrompt.OpenExecutableMessage", name), Localization.Get("MainPrompt.OpenAnyway")))
                return;
            var tempRoot = Path.Combine(Path.GetTempPath(), "S3Viewer");
            LocalFileSafety.DeleteStaleDirectories(tempRoot, TimeSpan.FromDays(1));
            var directory = Path.Combine(tempRoot, Guid.NewGuid().ToString("N"));
            var path = S3Path.SafeLocalPath(directory, name);
            await ViewModel.Service.DownloadObjectAsync(ViewModel.SelectedBucket.Name, item.Key, path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception error) { await ShowError(Localization.Get("MainPrompt.OpenObject"), error); }
    }

    private async void ExportCsv_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedBucket is null) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Localization.Get("MainPrompt.ExportObjects"),
            SuggestedFileName = $"{ViewModel.SelectedBucket.Name}-objects.csv",
            DefaultExtension = "csv"
        });
        if (file?.TryGetLocalPath() is { } destination) await ViewModel.ExportCsvAsync(destination);
    }

    private async void Sync_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedBucket is null || ViewModel.IsBucketView) return;
        var dialog = new SyncDialog(ViewModel.SelectedBucket.Name, ViewModel.CurrentPrefix);
        if (!await dialog.ShowDialog<bool>(this) || dialog.Options is not { } options) return;
        if (options.DeleteMissing)
        {
            var message = options.Direction == SyncDirection.Upload
                ? Localization.Format("MainPrompt.SyncDeleteRemoteMessage", $"{options.Bucket}/{options.Prefix}", options.LocalDirectory)
                : Localization.Format("MainPrompt.SyncDeleteLocalMessage", options.LocalDirectory, $"{options.Bucket}/{options.Prefix}");
            if (!await Confirm(Localization.Get("MainPrompt.SyncDeleteTitle"), message, Localization.Get("MainPrompt.Delete")))
                return;
        }
        ViewModel.Synchronize(options);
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
            await new MessageDialog(Localization.Get("MainPrompt.SelectBucket"),
                Localization.Get("MainPrompt.SelectBucketMessage")).ShowDialog<bool>(this);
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
        var paths = storageItems.Select(item => item.TryGetLocalPath()).OfType<string>()
            .Where(path => !string.IsNullOrWhiteSpace(path)).ToList();
        var files = paths.Where(File.Exists).ToList();
        if (files.Count > 0) ViewModel.UploadFiles(files);
        foreach (var directory in paths.Where(Directory.Exists)) ViewModel.UploadFolder(directory);
    }

    private Task<bool> Confirm(string title, string message, string accept) =>
        new MessageDialog(title, message, true, accept).ShowDialog<bool>(this);

    private Task ShowError(string title, Exception error) =>
        new MessageDialog(title, S3Error.Describe(error)).ShowDialog<bool>(this);
}
