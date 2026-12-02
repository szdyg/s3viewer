using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using S3Viewer.ViewModels;

namespace S3Viewer.Views;

public sealed partial class BucketConfigurationDialog : Window
{
    public BucketConfigurationDialog()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private BucketConfigurationViewModel ViewModel => (BucketConfigurationViewModel)DataContext!;

    private async void Operation_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (ViewModel.SelectedOperation is not null) await ViewModel.LoadAsync();
    }

    private async void Load_Click(object? sender, RoutedEventArgs e) => await ViewModel.LoadAsync();
    private async void Save_Click(object? sender, RoutedEventArgs e) => await ViewModel.SaveAsync();

    private async void Delete_Click(object? sender, RoutedEventArgs e)
    {
        var operation = ViewModel.SelectedOperation;
        if (operation is null) return;
        var result = await new MessageDialog(
            "Delete configuration",
            $"Delete the {operation.Title} configuration from '{ViewModel.Bucket}'? This does not delete the bucket or its objects.",
            true, "Delete").ShowDialog<bool>(this);
        if (result) await ViewModel.DeleteAsync();
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}
