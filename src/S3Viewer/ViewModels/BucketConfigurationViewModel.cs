using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using S3Viewer.Models;
using S3Viewer.Services;

namespace S3Viewer.ViewModels;

public sealed partial class BucketConfigurationViewModel : ObservableObject
{
    private readonly S3Service _service;
    private readonly string _bucket;

    public ObservableCollection<AdvancedOperationDescriptor> Operations { get; } = new(S3Service.GetAdvancedOperations());

    [ObservableProperty] private AdvancedOperationDescriptor? _selectedOperation;
    [ObservableProperty] private string _configurationId = "";
    [ObservableProperty] private string _currentJson = Localization.Get("Configuration.InitialJson");
    [ObservableProperty] private string _requestJson = "{}";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private bool _isBusy;

    public string Bucket => _bucket;

    public BucketConfigurationViewModel(S3Service service, string bucket)
    {
        _service = service;
        _bucket = bucket;
        SelectedOperation = Operations.FirstOrDefault(operation => operation.Id == "versioning");
    }

    public async Task LoadAsync()
    {
        if (SelectedOperation is null) return;
        await RunAsync(LoadCoreAsync);
    }

    private async Task LoadCoreAsync()
    {
        var document = await _service.LoadAdvancedAsync(SelectedOperation!.Id, _bucket, ConfigurationId);
        CurrentJson = document.CurrentJson;
        RequestJson = document.RequestJson;
        Status = Localization.Format("Configuration.Loaded", SelectedOperation.Title);
    }

    public async Task SaveAsync()
    {
        if (SelectedOperation is null || !SelectedOperation.CanWrite) return;
        await RunAsync(async () =>
        {
            await _service.SaveAdvancedAsync(SelectedOperation.Id, _bucket, ConfigurationId, RequestJson);
            Status = Localization.Format("Configuration.Saved", SelectedOperation.Title);
            await LoadCoreAsync();
        });
    }

    public async Task DeleteAsync()
    {
        if (SelectedOperation is null || !SelectedOperation.CanDelete) return;
        await RunAsync(async () =>
        {
            await _service.DeleteAdvancedAsync(SelectedOperation.Id, _bucket, ConfigurationId);
            Status = Localization.Format("Configuration.Deleted", SelectedOperation.Title);
            await LoadCoreAsync();
        });
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (IsBusy) return;
        IsBusy = true;
        Error = "";
        try { await action(); }
        catch (Exception error) { Error = S3Error.Describe(error); Status = Localization.Get("Configuration.Failed"); }
        finally { IsBusy = false; }
    }
}
