using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using S3Viewer.Models;
using S3Viewer.Services;

namespace S3Viewer.ViewModels;

public sealed partial class BucketConfigurationViewModel : ObservableObject
{
    private readonly S3Service _service;
    private readonly string _bucket;
    private AdvancedOperationDescriptor? _loadedOperation;

    public ObservableCollection<AdvancedOperationDescriptor> Operations { get; } = new(S3Service.GetAdvancedOperations());

    [ObservableProperty] private AdvancedOperationDescriptor? _selectedOperation;
    [ObservableProperty] private string _configurationId = "";
    [ObservableProperty] private ConfigurationForm? _editor;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _canSave;

    public string Bucket => _bucket;

    /// <summary>True when Save will delete the configuration because its enable toggle is off.</summary>
    public bool SaveWillDelete => CanSave && SelectedOperation!.CanDelete && Editor!.ShouldDelete;

    public BucketConfigurationViewModel(S3Service service, string bucket)
    {
        _service = service;
        _bucket = bucket;
        SelectedOperation = Operations.FirstOrDefault(operation => operation.Id == "versioning");
    }

    partial void OnSelectedOperationChanged(AdvancedOperationDescriptor? value)
    {
        // The placeholder form only shows the layout; saving is disabled until a load for this
        // operation succeeds so defaults can never overwrite the bucket's real configuration.
        _loadedOperation = null;
        Editor = value is null ? null : new ConfigurationForm(ConfigurationFormFactory.Create(value.Id), "{}");
        UpdateCanSave();
    }

    partial void OnIsBusyChanged(bool value) => UpdateCanSave();

    private void UpdateCanSave() =>
        CanSave = !IsBusy && Editor is not null && SelectedOperation is { CanWrite: true } operation && ReferenceEquals(_loadedOperation, operation);

    public async Task LoadAsync()
    {
        if (SelectedOperation is null) return;
        await RunAsync(LoadCoreAsync);
    }

    private async Task LoadCoreAsync()
    {
        // Selection changes while a load is in flight are dropped by the IsBusy guard, so keep
        // loading until the result matches the operation that is still selected.
        while (SelectedOperation is { } operation)
        {
            var document = await _service.LoadAdvancedAsync(operation.Id, _bucket, ConfigurationId);
            if (!ReferenceEquals(SelectedOperation, operation)) continue;
            var source = operation.CanWrite ? document.RequestJson : document.HasConfiguration ? document.CurrentJson : "{}";
            Editor = new ConfigurationForm(ConfigurationFormFactory.Create(operation.Id), source);
            _loadedOperation = operation;
            UpdateCanSave();
            Status = Localization.Format("Configuration.Loaded", operation.Title);
            return;
        }
    }

    public async Task SaveAsync()
    {
        if (!CanSave) return;
        var operation = SelectedOperation!;
        var editor = Editor!;
        await RunAsync(async () =>
        {
            if (editor.ShouldDelete && operation.CanDelete)
            {
                await _service.DeleteAdvancedAsync(operation.Id, _bucket, ConfigurationId);
                Status = Localization.Format("Configuration.Deleted", operation.Title);
            }
            else
            {
                await _service.SaveAdvancedAsync(operation.Id, _bucket, ConfigurationId, editor.BuildRequestJson());
                Status = Localization.Format("Configuration.Saved", operation.Title);
            }
            await LoadCoreAsync();
        });
    }

    public async Task DeleteAsync()
    {
        if (SelectedOperation is not { CanDelete: true } operation) return;
        await RunAsync(async () =>
        {
            await _service.DeleteAdvancedAsync(operation.Id, _bucket, ConfigurationId);
            Status = Localization.Format("Configuration.Deleted", operation.Title);
            await LoadCoreAsync();
        });
    }

    public void AddItem(ConfigurationGroup group) => group.AddItem();

    public void RemoveItem(ConfigurationGroup group, ConfigurationItem item) => group.RemoveItem(item);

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
