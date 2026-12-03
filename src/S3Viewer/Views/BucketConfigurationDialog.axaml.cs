using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using S3Viewer.Models;
using S3Viewer.Services;
using S3Viewer.ViewModels;

namespace S3Viewer.Views;

public sealed partial class BucketConfigurationDialog : Window
{
    private bool _isOpen;

    public BucketConfigurationDialog()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private BucketConfigurationViewModel ViewModel => (BucketConfigurationViewModel)DataContext!;

    private async void Dialog_Opened(object? sender, EventArgs e)
    {
        _isOpen = true;
        await ViewModel.LoadAsync();
    }

    private async void Operation_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_isOpen && ViewModel.SelectedOperation is not null) await ViewModel.LoadAsync();
    }

    private async void Load_Click(object? sender, RoutedEventArgs e) => await ViewModel.LoadAsync();
    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        // Unchecking an enable toggle turns Save into a delete; confirm it like the Delete button.
        if (ViewModel.SaveWillDelete && !await ConfirmDeleteAsync()) return;
        await ViewModel.SaveAsync();
    }

    private void AddItem_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ConfigurationGroup group }) ViewModel.AddItem(group);
    }

    private void RemoveItem_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ConfigurationItem item } || ViewModel.Editor is null) return;
        var group = ViewModel.Editor.Groups.FirstOrDefault(candidate => candidate.Items.Contains(item));
        if (group is not null) ViewModel.RemoveItem(group, item);
    }

    private async void Delete_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedOperation is not null && await ConfirmDeleteAsync()) await ViewModel.DeleteAsync();
    }

    private async Task<bool> ConfirmDeleteAsync()
    {
        var operation = ViewModel.SelectedOperation;
        if (operation is null) return false;
        return await new MessageDialog(
            Localization.Get("Configuration.DeleteTitle"),
            Localization.Format("Configuration.DeleteMessage", operation.Title, ViewModel.Bucket),
            true, Localization.Get("Configuration.DeleteAction")).ShowDialog<bool>(this);
    }

    private void Close_Click(object? sender, RoutedEventArgs e)
    {
        _isOpen = false;
        Close();
    }
}
