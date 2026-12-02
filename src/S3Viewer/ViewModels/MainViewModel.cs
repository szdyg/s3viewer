using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using S3Viewer.Models;
using S3Viewer.Services;

namespace S3Viewer.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly ProfileStore _profileStore;
    private readonly IS3ClientFactory _clientFactory;
    private readonly List<BucketItem> _allBuckets = [];
    private readonly List<ObjectItem> _allObjects = [];
    private readonly List<string> _pageTokens = [];
    private S3Service? _service;

    public ObservableCollection<ConnectionProfile> Profiles { get; } = [];
    public ObservableCollection<BucketItem> Buckets { get; } = [];
    public ObservableCollection<ObjectItem> Objects { get; } = [];
    public ObservableCollection<TransferItem> Transfers { get; } = [];
    public List<ObjectItem> SelectedObjects { get; } = [];

    [ObservableProperty] private ConnectionProfile? _selectedProfile;
    [ObservableProperty] private BucketItem? _selectedBucket;
    [ObservableProperty] private string _currentPrefix = "";
    [ObservableProperty] private string _pageTitle = "Buckets";
    [ObservableProperty] private string _status = "Add a connection to get started.";
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isBucketView = true;
    [ObservableProperty] private bool _hasNextPage;
    [ObservableProperty] private string _bucketFilter = "";
    [ObservableProperty] private string _objectFilter = "";
    [ObservableProperty] private string _providerLabel = "No connection";
    [ObservableProperty] private int _selectedCount;

    public S3Service Service => _service ?? throw new InvalidOperationException("Connect to an S3 account first.");
    public bool CanGoBack => !IsBucketView;
    public bool CanGoUp => !IsBucketView && CurrentPrefix.Length > 0;
    public bool CanGoPreviousPage => _pageTokens.Count > 1;
    public string LocationText => IsBucketView ? "All buckets" : $"{SelectedBucket?.Name}/{CurrentPrefix}";
    public string GlobalFilter
    {
        get => IsBucketView ? BucketFilter : ObjectFilter;
        set
        {
            if (IsBucketView) BucketFilter = value;
            else ObjectFilter = value;
            OnPropertyChanged();
        }
    }
    public string ResultSummary => IsBucketView
        ? $"Showing {Buckets.Count} of {_allBuckets.Count} buckets"
        : $"Showing {Objects.Count} of {_allObjects.Count} objects on this page";

    public MainViewModel(ProfileStore profileStore, IS3ClientFactory clientFactory)
    {
        _profileStore = profileStore;
        _clientFactory = clientFactory;
    }

    public async Task InitializeAsync()
    {
        try
        {
            var profiles = await _profileStore.LoadAsync();
            Profiles.Clear();
            foreach (var profile in profiles) Profiles.Add(profile);
            if (Profiles.Count > 0)
            {
                SelectedProfile = Profiles[0];
                await ConnectAsync();
            }
        }
        catch (Exception error)
        {
            Error = S3Error.Describe(error);
            Status = "Connections could not be loaded.";
        }
    }

    public async Task SaveProfileAsync(ConnectionProfile profile, ConnectionProfile? original = null)
    {
        if (original is null)
        {
            Profiles.Add(profile);
        }
        else
        {
            profile.Id = original.Id;
            var index = Profiles.IndexOf(original);
            if (index >= 0) Profiles[index] = profile;
        }
        await _profileStore.SaveAsync(Profiles);
        SelectedProfile = profile;
        Status = $"Saved connection '{profile.Name}'.";
    }

    public async Task DeleteProfileAsync(ConnectionProfile profile)
    {
        Profiles.Remove(profile);
        await _profileStore.SaveAsync(Profiles);
        if (SelectedProfile?.Id == profile.Id)
        {
            _service?.Dispose();
            _service = null;
            SelectedProfile = null;
            ResetBrowser();
        }
        Status = $"Removed connection '{profile.Name}'.";
    }

    public async Task ConnectAsync()
    {
        if (SelectedProfile is null) return;
        await RunBusyAsync(async () =>
        {
            _service?.Dispose();
            _service = new S3Service(SelectedProfile, _clientFactory);
            ProviderLabel = $"{SelectedProfile.Provider} · {SelectedProfile.Region}";
            await RefreshBucketsCoreAsync();
            Status = $"Connected to {SelectedProfile.Name}.";
        });
    }

    public async Task RefreshBucketsAsync() => await RunBusyAsync(RefreshBucketsCoreAsync);

    public async Task CreateBucketAsync(string name)
    {
        await RunBusyAsync(async () =>
        {
            await Service.CreateBucketAsync(name, SelectedProfile!.Region, SelectedProfile.IsCustomEndpoint);
            await RefreshBucketsCoreAsync();
            SelectedBucket = Buckets.FirstOrDefault(bucket => bucket.Name == name);
            Status = $"Created bucket '{name}'.";
        });
    }

    public async Task DeleteBucketAsync(BucketItem bucket)
    {
        await RunBusyAsync(async () =>
        {
            await Service.DeleteBucketAsync(bucket.Name);
            await RefreshBucketsCoreAsync();
            Status = $"Deleted bucket '{bucket.Name}'.";
        });
    }

    public async Task OpenBucketAsync(BucketItem bucket)
    {
        SelectedBucket = bucket;
        IsBucketView = false;
        PageTitle = bucket.Name;
        CurrentPrefix = "";
        _pageTokens.Clear();
        await RefreshObjectsAsync();
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(LocationText));
    }

    public async Task ShowBucketsAsync()
    {
        IsBucketView = true;
        PageTitle = "Buckets";
        CurrentPrefix = "";
        SelectedObjects.Clear();
        SelectedCount = 0;
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoUp));
        OnPropertyChanged(nameof(LocationText));
        OnPropertyChanged(nameof(ResultSummary));
        await RefreshBucketsAsync();
    }

    public async Task OpenFolderAsync(ObjectItem item)
    {
        if (!item.IsFolder) return;
        CurrentPrefix = item.Key;
        _pageTokens.Clear();
        await RefreshObjectsAsync();
        OnPropertyChanged(nameof(CanGoUp));
        OnPropertyChanged(nameof(LocationText));
    }

    public async Task GoUpAsync()
    {
        if (!CanGoUp) return;
        CurrentPrefix = S3Path.ParentPrefix(CurrentPrefix);
        _pageTokens.Clear();
        await RefreshObjectsAsync();
        OnPropertyChanged(nameof(CanGoUp));
        OnPropertyChanged(nameof(LocationText));
    }

    public async Task RefreshObjectsAsync()
    {
        if (SelectedBucket is null) return;
        await RunBusyAsync(async () =>
        {
            var page = await Service.ListObjectsAsync(SelectedBucket.Name, CurrentPrefix);
            _allObjects.Clear();
            _allObjects.AddRange(page.Items);
            NextPageToken = page.NextToken;
            HasNextPage = page.IsTruncated;
            _pageTokens.Clear();
            _pageTokens.Add("");
            FilterObjects();
            Status = $"Loaded {_allObjects.Count} objects from '{SelectedBucket.Name}'.";
        });
    }

    private string? NextPageToken { get; set; }

    public async Task NextPageAsync()
    {
        if (!HasNextPage || SelectedBucket is null) return;
        var token = NextPageToken;
        await RunBusyAsync(async () =>
        {
            var page = await Service.ListObjectsAsync(SelectedBucket.Name, CurrentPrefix, token);
            _allObjects.Clear();
            _allObjects.AddRange(page.Items);
            NextPageToken = page.NextToken;
            HasNextPage = page.IsTruncated;
            if (_pageTokens.Count == 0) _pageTokens.Add("");
            if (_pageTokens[^1] != token) _pageTokens.Add(token ?? "");
            FilterObjects();
        });
        OnPropertyChanged(nameof(CanGoPreviousPage));
    }

    public async Task PreviousPageAsync()
    {
        if (_pageTokens.Count <= 1 || SelectedBucket is null) return;
        _pageTokens.RemoveAt(_pageTokens.Count - 1);
        var token = _pageTokens[^1];
        await RunBusyAsync(async () =>
        {
            var page = await Service.ListObjectsAsync(SelectedBucket.Name, CurrentPrefix, token);
            _allObjects.Clear();
            _allObjects.AddRange(page.Items);
            NextPageToken = page.NextToken;
            HasNextPage = page.IsTruncated;
            FilterObjects();
        });
        OnPropertyChanged(nameof(CanGoPreviousPage));
    }

    public async Task CreateFolderAsync(string name)
    {
        await RunBusyAsync(async () =>
        {
            await Service.CreateFolderAsync(SelectedBucket!.Name, CurrentPrefix, name);
            await RefreshObjectsCoreAsync();
            Status = $"Created folder '{name}'.";
        });
    }

    public void UploadFiles(IReadOnlyList<string> paths) => StartTransfer(
        $"Upload {paths.Count} file{(paths.Count == 1 ? "" : "s")}", "Upload",
        (progress, ct) => Service.UploadFilesAsync(paths, SelectedBucket!.Name, CurrentPrefix, progress, ct));

    public void UploadFolder(string path) => StartTransfer(
        $"Upload {Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar))}", "Upload",
        (progress, ct) => Service.UploadDirectoryAsync(path, SelectedBucket!.Name, CurrentPrefix, progress, ct));

    public void DownloadSelection(string destination)
    {
        var keys = SelectedObjects.Select(item => item.Key).ToList();
        StartTransfer($"Download {keys.Count} item{(keys.Count == 1 ? "" : "s")}", "Download",
            (progress, ct) => Service.DownloadObjectsAsync(SelectedBucket!.Name, keys, destination, progress, ct));
    }

    public void DownloadBucket(string destination) => StartTransfer(
        $"Download {SelectedBucket!.Name}", "Download",
        (progress, ct) => Service.DownloadObjectsAsync(SelectedBucket.Name, [CurrentPrefix], destination, progress, ct));

    public async Task DeleteSelectionAsync()
    {
        var keys = SelectedObjects.Select(item => item.Key).ToList();
        if (keys.Count == 0) return;
        await RunBusyAsync(async () =>
        {
            await Service.DeleteObjectsAsync(SelectedBucket!.Name, keys);
            await RefreshObjectsCoreAsync();
            Status = $"Deleted {keys.Count} selected item{(keys.Count == 1 ? "" : "s")}.";
        });
    }

    public void CopySelection(string destinationBucket, string destinationPrefix, bool move)
    {
        var keys = SelectedObjects.Select(item => item.Key).ToList();
        if (keys.Count == 0) return;
        StartTransfer($"{(move ? "Move" : "Copy")} {keys.Count} item{(keys.Count == 1 ? "" : "s")}", move ? "Move" : "Copy",
            (progress, ct) => Service.CopyObjectsAsync(
                SelectedBucket!.Name, keys, CurrentPrefix, destinationBucket, destinationPrefix, move, progress, ct));
    }

    public void CopyPrefix(string destinationBucket, string destinationPrefix, bool move)
    {
        StartTransfer($"{(move ? "Move" : "Copy")} prefix {CurrentPrefix}", move ? "Move" : "Copy",
            (progress, ct) => Service.CopyObjectsAsync(
                SelectedBucket!.Name, [CurrentPrefix], CurrentPrefix, destinationBucket, destinationPrefix, move, progress, ct));
    }

    public async Task RenameAsync(ObjectItem item, string newName)
    {
        var destination = S3Path.Combine(CurrentPrefix, newName);
        if (item.IsFolder) destination = destination.TrimEnd('/') + "/";
        await RunBusyAsync(async () =>
        {
            if (item.IsFolder)
            {
                await Service.CopyObjectsAsync(SelectedBucket!.Name, [item.Key], item.Key, SelectedBucket.Name, destination, true);
            }
            else
            {
                await Service.CopyObjectAsync(SelectedBucket!.Name, item.Key, SelectedBucket.Name, destination);
                await Service.DeleteObjectsAsync(SelectedBucket.Name, [item.Key]);
            }
            await RefreshObjectsCoreAsync();
            Status = $"Renamed '{item.DisplayName}' to '{newName}'.";
        });
    }

    public async Task RestoreSelectionAsync(int days, string tier)
    {
        var files = SelectedObjects.Where(item => !item.IsFolder).ToList();
        await RunBusyAsync(async () =>
        {
            foreach (var item in files) await Service.RestoreObjectAsync(SelectedBucket!.Name, item.Key, days, tier);
            Status = $"Requested restore for {files.Count} object{(files.Count == 1 ? "" : "s")}.";
        });
    }

    public string PresignSelection(TimeSpan lifetime)
    {
        var item = SelectedObjects.FirstOrDefault(item => !item.IsFolder)
            ?? throw new InvalidOperationException("Select a file to generate a URL.");
        return Service.GetPresignedUrl(SelectedBucket!.Name, item.Key, lifetime, item.VersionId);
    }

    public void Synchronize(SyncOptions options) => StartTransfer(
        $"Synchronize {options.Direction}", "Sync", async (progress, ct) =>
        {
            await Service.SynchronizeAsync(options, progress, ct);
        });

    public async Task ExportCsvAsync(string destination)
    {
        await RunBusyAsync(async () =>
        {
            await Service.ExportObjectsCsvAsync(SelectedBucket!.Name, CurrentPrefix, destination);
            Status = $"Exported object list to '{destination}'.";
        });
    }

    public void CancelTransfer(TransferItem item) => item.Cancellation.Cancel();

    partial void OnBucketFilterChanged(string value)
    {
        FilterBuckets();
        OnPropertyChanged(nameof(GlobalFilter));
    }
    partial void OnObjectFilterChanged(string value)
    {
        FilterObjects();
        OnPropertyChanged(nameof(GlobalFilter));
    }
    partial void OnIsBucketViewChanged(bool value)
    {
        OnPropertyChanged(nameof(ResultSummary));
        OnPropertyChanged(nameof(GlobalFilter));
    }

    public void SetSelection(IEnumerable<ObjectItem> items)
    {
        SelectedObjects.Clear();
        SelectedObjects.AddRange(items);
        SelectedCount = SelectedObjects.Count;
    }

    private async Task RefreshBucketsCoreAsync()
    {
        var buckets = await Service.ListBucketsAsync();
        _allBuckets.Clear();
        _allBuckets.AddRange(buckets);
        IsBucketView = true;
        PageTitle = "Buckets";
        FilterBuckets();
        OnPropertyChanged(nameof(LocationText));
    }

    private async Task RefreshObjectsCoreAsync()
    {
        var page = await Service.ListObjectsAsync(SelectedBucket!.Name, CurrentPrefix);
        _allObjects.Clear();
        _allObjects.AddRange(page.Items);
        NextPageToken = page.NextToken;
        HasNextPage = page.IsTruncated;
        FilterObjects();
    }

    private void FilterBuckets()
    {
        Buckets.Clear();
        foreach (var bucket in _allBuckets.Where(bucket => string.IsNullOrWhiteSpace(BucketFilter) ||
                     bucket.Name.Contains(BucketFilter, StringComparison.OrdinalIgnoreCase))) Buckets.Add(bucket);
        OnPropertyChanged(nameof(ResultSummary));
    }

    private void FilterObjects()
    {
        Objects.Clear();
        foreach (var item in _allObjects.Where(item => string.IsNullOrWhiteSpace(ObjectFilter) ||
                     item.DisplayName.Contains(ObjectFilter, StringComparison.OrdinalIgnoreCase))) Objects.Add(item);
        OnPropertyChanged(nameof(ResultSummary));
    }

    private async Task RunBusyAsync(Func<Task> action)
    {
        if (IsBusy) return;
        IsBusy = true;
        Error = "";
        try
        {
            await action();
        }
        catch (Exception error)
        {
            Error = S3Error.Describe(error);
            Status = "The operation failed.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void StartTransfer(string title, string direction, Func<IProgress<TransferProgress>, CancellationToken, Task> action)
    {
        var item = new TransferItem
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = title,
            Direction = direction
        };
        Transfers.Insert(0, item);
        item.Status = "Running";
        _ = Task.Run(async () =>
        {
            try
            {
                var progress = new Progress<TransferProgress>(value =>
                {
                    item.Progress = value.TotalBytes > 0 ? value.BytesDone * 100d / value.TotalBytes : 0;
                    item.Detail = value.Detail;
                });
                await action(progress, item.Cancellation.Token);
                item.Progress = 100;
                item.Status = "Completed";
                item.IsCompleted = true;
                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    if (!IsBucketView && SelectedBucket is not null && !IsBusy) await RefreshObjectsAsync();
                });
            }
            catch (OperationCanceledException)
            {
                item.Status = "Cancelled";
                item.IsFaulted = true;
            }
            catch (Exception error)
            {
                item.Status = "Failed";
                item.Detail = S3Error.Describe(error);
                item.IsFaulted = true;
            }
        });
    }

    private void ResetBrowser()
    {
        _allBuckets.Clear();
        _allObjects.Clear();
        Buckets.Clear();
        Objects.Clear();
        SelectedBucket = null;
        IsBucketView = true;
        PageTitle = "Buckets";
        ProviderLabel = "No connection";
        Status = "Add a connection to get started.";
    }

    public void Dispose()
    {
        _service?.Dispose();
        foreach (var transfer in Transfers) transfer.Cancellation.Cancel();
    }
}
