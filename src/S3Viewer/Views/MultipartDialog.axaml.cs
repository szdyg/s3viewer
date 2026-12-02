using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using S3Viewer.Models;
using S3Viewer.Services;

namespace S3Viewer.Views;

public sealed partial class MultipartDialog : Window
{
    private readonly S3Service _service;
    private readonly string _bucket;
    private readonly ObservableCollection<MultipartUploadItem> _items = [];

    public MultipartDialog(S3Service service, string bucket)
    {
        AvaloniaXamlLoader.Load(this);
        _service = service;
        _bucket = bucket;
        this.FindControl<DataGrid>("UploadsGrid")!.ItemsSource = _items;
    }

    public async Task LoadAsync()
    {
        try
        {
            _items.Clear();
            foreach (var item in await _service.ListMultipartUploadsAsync(_bucket)) _items.Add(item);
            this.FindControl<TextBlock>("StatusText")!.Text = _items.Count == 1
                ? Localization.Get("Dialog.IncompleteUploadOne")
                : Localization.Format("Dialog.IncompleteUploadMany", _items.Count);
        }
        catch (Exception error) { this.FindControl<TextBlock>("StatusText")!.Text = S3Error.Describe(error); }
    }

    private async void Refresh_Click(object? sender, RoutedEventArgs e) => await LoadAsync();

    private async void Abort_Click(object? sender, RoutedEventArgs e)
    {
        var selected = this.FindControl<DataGrid>("UploadsGrid")!.SelectedItems.Cast<MultipartUploadItem>().ToList();
        if (selected.Count == 0) return;
        var message = selected.Count == 1
            ? Localization.Get("Dialog.AbortUploadOne")
            : Localization.Format("Dialog.AbortUploadMany", selected.Count);
        if (!await new MessageDialog(Localization.Get("Dialog.AbortMultipartTitle"), message, true, Localization.Get("Dialog.Abort")).ShowDialog<bool>(this)) return;
        try
        {
            foreach (var item in selected) await _service.AbortMultipartUploadAsync(_bucket, item.Key, item.UploadId);
            await LoadAsync();
        }
        catch (Exception error) { this.FindControl<TextBlock>("StatusText")!.Text = S3Error.Describe(error); }
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}
