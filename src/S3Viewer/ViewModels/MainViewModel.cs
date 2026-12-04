using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using S3Viewer.Models;
using S3Viewer.Services;

namespace S3Viewer.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly ProfileStore _profileStore;
    private readonly IS3ClientFactory _clientFactory;
    private readonly AppSettingsStore _settingsStore;
    private readonly List<BucketItem> _allBuckets = [];
    private readonly List<ObjectItem> _allObjects = [];
    // Continuation tokens of the pages leading to the current one; "" is the first page.
    private readonly List<string> _pageTokens = [];
    // Background transfers keep using the service they started with; a replaced service is only
    // disposed after its last transfer finishes. Leases are released from thread-pool threads.
    private readonly object _leaseGate = new();
    private readonly Dictionary<S3Service, int> _leases = [];
    private readonly HashSet<S3Service> _retired = [];
    private S3Service? _service;
    private ConnectionProfile? _connectedProfile;
    private bool _languageReady;

    public ObservableCollection<ConnectionProfile> Profiles { get; } = [];
    public ObservableCollection<BucketItem> Buckets { get; } = [];
    public ObservableCollection<ObjectItem> Objects { get; } = [];
    public ObservableCollection<TransferItem> Transfers { get; } = [];
    public List<ObjectItem> SelectedObjects { get; } = [];

    [ObservableProperty] private ConnectionProfile? _selectedProfile;
    [ObservableProperty] private BucketItem? _selectedBucket;
    [ObservableProperty] private string _currentPrefix = "";
    [ObservableProperty] private string _pageTitle = Localization.Get("Main.Buckets");
    [ObservableProperty] private string _status = Localization.Get("Status.AddConnection");
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isBucketView = true;
    [ObservableProperty] private bool _hasNextPage;
    [ObservableProperty] private string _bucketFilter = "";
    [ObservableProperty] private string _objectFilter = "";
    [ObservableProperty] private string _regionLabel = Localization.Get("Status.NoConnection");
    [ObservableProperty] private int _selectedCount;

    public IReadOnlyList<LanguageOption> Languages => Localization.Languages;
    public LanguageOption SelectedLanguage { get; private set; } =
        Localization.Languages.First(language => language.Code == Localization.CurrentLanguage);
    public bool IsLanguageReady => _languageReady;
    public S3Service Service => _service ?? throw new InvalidOperationException(Localization.Get("Status.ConnectFirst"));
    /// <summary>The profile the live <see cref="Service"/> was created from (may differ from <see cref="SelectedProfile"/>).</summary>
    public ConnectionProfile? ConnectedProfile => _connectedProfile;
    public bool CanGoBack => !IsBucketView;
    public bool CanGoUp => !IsBucketView && CurrentPrefix.Length > 0;
    public bool CanGoPreviousPage => _pageTokens.Count > 1;
    public string LocationText => IsBucketView ? Localization.Get("Main.AllBuckets") : $"{SelectedBucket?.Name}/{CurrentPrefix}";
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
        ? Localization.Format("Status.BucketsSummary", Buckets.Count, _allBuckets.Count)
        : Localization.Format("Status.ObjectsSummary", Objects.Count, _allObjects.Count);
    public string SelectedCountText => Localization.Format("Main.SelectedCountFormat", SelectedCount);

    public MainViewModel(ProfileStore profileStore, IS3ClientFactory clientFactory, AppSettingsStore? settingsStore = null)
    {
        _profileStore = profileStore;
        _clientFactory = clientFactory;
        _settingsStore = settingsStore ?? new AppSettingsStore();
    }

    public async Task ChangeLanguageAsync(LanguageOption? language)
    {
        if (language is null || language.Code == SelectedLanguage.Code) return;
        SelectedLanguage = language;
        OnPropertyChanged(nameof(SelectedLanguage));
        Localization.SetLanguage(language.Code);
        RefreshLocalizedText();
        if (!_languageReady) return;
        try
        {
            await _settingsStore.SaveAsync(new AppSettings(language.Code));
        }
        catch
        {
            Status = Localization.Get("Status.LanguageSaveFailed");
        }
    }

    public async Task InitializeAsync()
    {
        try
        {
            var settings = await _settingsStore.LoadAsync();
            ApplyLanguage(settings.Language);
        }
        catch (Exception error)
        {
            ApplyLanguage(Localization.English);
            Error = S3Error.Describe(error);
            Status = Localization.Get("Status.SettingsLoadFailed");
        }
        finally
        {
            _languageReady = true;
            OnPropertyChanged(nameof(IsLanguageReady));
        }

        try
        {
            var profiles = await _profileStore.LoadAsync();
            Profiles.Clear();
            foreach (var profile in profiles) Profiles.Add(profile);
            var unavailable = Profiles.Where(profile => profile.CredentialsUnavailable).Select(profile => profile.Name).ToList();
            if (Profiles.Count > 0)
            {
                SelectedProfile = Profiles[0];
                if (!Profiles[0].CredentialsUnavailable) await ConnectAsync();
            }
            if (unavailable.Count > 0)
                Status = Localization.Format("Status.CredentialsUnavailable", string.Join(", ", unavailable));
        }
        catch (Exception error)
        {
            Error = S3Error.Describe(error);
            Status = Localization.Get("Status.ConnectionsLoadFailed");
        }
    }

    public async Task SaveProfileAsync(ConnectionProfile profile, ConnectionProfile? original = null)
    {
        var index = original is null ? -1 : Profiles.IndexOf(original);
        if (original is null)
        {
            Profiles.Add(profile);
        }
        else
        {
            profile.Id = original.Id;
            if (index >= 0) Profiles[index] = profile;
        }
        try
        {
            await _profileStore.SaveAsync(Profiles);
        }
        catch
        {
            // Keep the in-memory list identical to what is on disk.
            if (original is null) Profiles.Remove(profile);
            else if (index >= 0) Profiles[index] = original;
            throw;
        }
        SelectedProfile = profile;
        Status = Localization.Format("Status.SavedConnection", profile.Name);
    }

    public async Task DeleteProfileAsync(ConnectionProfile profile)
    {
        var index = Profiles.IndexOf(profile);
        Profiles.Remove(profile);
        try
        {
            await _profileStore.SaveAsync(Profiles);
        }
        catch
        {
            if (index >= 0) Profiles.Insert(index, profile);
            throw;
        }
        // Only after the file no longer references them; macOS/Linux keep secrets outside the file.
        await _profileStore.DeleteSecretsAsync(profile);
        if (_connectedProfile?.Id == profile.Id) Disconnect();
        if (SelectedProfile is null || SelectedProfile.Id == profile.Id) SelectedProfile = _connectedProfile;
        Status = Localization.Format("Status.RemovedConnection", profile.Name);
    }

    public async Task ConnectAsync()
    {
        if (SelectedProfile is not { } profile) return;
        await RunBusyAsync(async () =>
        {
            S3Service? service = null;
            try
            {
                // Build and verify the new client before retiring the old one, so a failure never
                // leaves _service pointing at a disposed instance.
                service = new S3Service(profile, _clientFactory);
                var buckets = await service.ListBucketsAsync();
                ReplaceService(service, profile);
                service = null;
                ResetNavigation();
                RegionLabel = profile.Region;
                ApplyBuckets(buckets);
                Status = Localization.Format("Status.Connected", profile.Name);
            }
            catch
            {
                service?.Dispose();
                // Do not keep showing the previous account's buckets as if they belonged to this one.
                Disconnect();
                throw;
            }
        });
    }

    public async Task RefreshBucketsAsync() => await RunBusyAsync(RefreshBucketsCoreAsync);

    public async Task CreateBucketAsync(string name)
    {
        await RunBusyAsync(async () =>
        {
            var profile = _connectedProfile ?? throw new InvalidOperationException(Localization.Get("Status.ConnectFirst"));
            await Service.CreateBucketAsync(name, profile.Region, profile.IsCustomEndpoint);
            await RefreshBucketsCoreAsync();
            SelectedBucket = Buckets.FirstOrDefault(bucket => bucket.Name == name);
            Status = Localization.Format("Status.CreatedBucket", name);
        });
    }

    public async Task DeleteBucketAsync(BucketItem bucket)
    {
        await RunBusyAsync(async () =>
        {
            await Service.DeleteBucketAsync(bucket.Name);
            await RefreshBucketsCoreAsync();
            Status = Localization.Format("Status.DeletedBucket", bucket.Name);
        });
    }

    public Task OpenBucketAsync(BucketItem bucket) => NavigateAsync(bucket, "");

    public async Task ShowBucketsAsync()
    {
        await RunBusyAsync(async () =>
        {
            var buckets = await Service.ListBucketsAsync();
            CurrentPrefix = "";
            SetSelection([]);
            ApplyBuckets(buckets);
            NotifyNavigation();
        });
    }

    public async Task OpenFolderAsync(ObjectItem item)
    {
        if (!item.IsFolder || SelectedBucket is not { } bucket) return;
        await NavigateAsync(bucket, item.Key);
    }

    public async Task GoUpAsync()
    {
        if (!CanGoUp || SelectedBucket is not { } bucket) return;
        await NavigateAsync(bucket, S3Path.ParentPrefix(CurrentPrefix));
    }

    public async Task RefreshObjectsAsync()
    {
        if (SelectedBucket is null) return;
        await RunBusyAsync(async () =>
        {
            await RefreshObjectsCoreAsync();
            Status = Localization.Format("Status.LoadedObjects", _allObjects.Count, SelectedBucket!.Name);
        });
    }

    private string? NextPageToken { get; set; }

    public async Task NextPageAsync()
    {
        if (!HasNextPage || SelectedBucket is not { } bucket || string.IsNullOrEmpty(NextPageToken)) return;
        var token = NextPageToken;
        var prefix = CurrentPrefix;
        await RunBusyAsync(async () =>
        {
            var page = await Service.ListObjectsAsync(bucket.Name, prefix, token);
            ApplyPage(page);
            // Only record the page once it has actually been shown.
            _pageTokens.Add(token);
            OnPropertyChanged(nameof(CanGoPreviousPage));
        });
    }

    public async Task PreviousPageAsync()
    {
        if (_pageTokens.Count <= 1 || SelectedBucket is not { } bucket) return;
        var token = _pageTokens[^2];
        var prefix = CurrentPrefix;
        await RunBusyAsync(async () =>
        {
            var page = await Service.ListObjectsAsync(bucket.Name, prefix, token.Length == 0 ? null : token);
            ApplyPage(page);
            _pageTokens.RemoveAt(_pageTokens.Count - 1);
            OnPropertyChanged(nameof(CanGoPreviousPage));
        });
    }

    public async Task CreateFolderAsync(string name)
    {
        await RunBusyAsync(async () =>
        {
            await Service.CreateFolderAsync(SelectedBucket!.Name, CurrentPrefix, name);
            await RefreshObjectsCoreAsync();
            Status = Localization.Format("Status.CreatedFolder", name);
        });
    }

    // Transfers capture the bucket and prefix when they are started; the user may navigate away
    // before the background task reads them.
    public void UploadFiles(IReadOnlyList<string> paths)
    {
        if (SelectedBucket is not { } bucket) return;
        var prefix = CurrentPrefix;
        StartTransfer(Localization.Format("Transfer.UploadFiles", paths.Count), Localization.Get("Transfer.Upload"),
            (service, progress, ct) => service.UploadFilesAsync(paths, bucket.Name, prefix, progress, ct));
    }

    public void UploadFolder(string path)
    {
        if (SelectedBucket is not { } bucket) return;
        var prefix = CurrentPrefix;
        StartTransfer(
            Localization.Format("Transfer.UploadFolder", Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar))),
            Localization.Get("Transfer.Upload"),
            (service, progress, ct) => service.UploadDirectoryAsync(path, bucket.Name, prefix, progress, ct));
    }

    public void DownloadSelection(string destination)
    {
        if (SelectedBucket is not { } bucket) return;
        var keys = SelectedObjects.Select(item => item.Key).ToList();
        var prefix = CurrentPrefix;
        StartTransfer(Localization.Format("Transfer.DownloadItems", keys.Count), Localization.Get("Transfer.Download"),
            (service, progress, ct) => service.DownloadObjectsAsync(bucket.Name, keys, destination, prefix, progress, ct));
    }

    public void DownloadBucket(string destination)
    {
        if (SelectedBucket is not { } bucket) return;
        var prefix = CurrentPrefix;
        StartTransfer(Localization.Format("Transfer.DownloadBucket", bucket.Name), Localization.Get("Transfer.Download"),
            (service, progress, ct) => service.DownloadObjectsAsync(bucket.Name, [prefix], destination, prefix, progress, ct));
    }

    public async Task DeleteSelectionAsync()
    {
        var keys = SelectedObjects.Select(item => item.Key).ToList();
        if (keys.Count == 0 || SelectedBucket is not { } bucket) return;
        await RunBusyAsync(async () =>
        {
            await Service.DeleteObjectsAsync(bucket.Name, keys);
            await RefreshObjectsCoreAsync();
            Status = Localization.Format("Status.DeletedSelection", keys.Count);
        });
    }

    public void CopySelection(string destinationBucket, string destinationPrefix, bool move)
    {
        var keys = SelectedObjects.Select(item => item.Key).ToList();
        if (keys.Count == 0 || SelectedBucket is not { } bucket) return;
        var prefix = CurrentPrefix;
        StartTransfer(Localization.Format(move ? "Transfer.MoveItems" : "Transfer.CopyItems", keys.Count),
            Localization.Get(move ? "Transfer.Move" : "Transfer.Copy"),
            (service, progress, ct) => service.CopyObjectsAsync(
                bucket.Name, keys, prefix, destinationBucket, destinationPrefix, move, progress, ct));
    }

    public void CopyPrefix(string destinationBucket, string destinationPrefix, bool move)
    {
        if (SelectedBucket is not { } bucket) return;
        var prefix = CurrentPrefix;
        StartTransfer(Localization.Format(move ? "Transfer.MovePrefix" : "Transfer.CopyPrefix", prefix),
            Localization.Get(move ? "Transfer.Move" : "Transfer.Copy"),
            (service, progress, ct) => service.CopyObjectsAsync(
                bucket.Name, [prefix], prefix, destinationBucket, destinationPrefix, move, progress, ct));
    }

    public async Task RenameAsync(ObjectItem item, string newName)
    {
        if (SelectedBucket is not { } bucket) return;
        var prefix = CurrentPrefix;
        await RunBusyAsync(async () =>
        {
            var destination = S3Path.Combine(prefix, newName);
            if (item.IsFolder) destination = destination.TrimEnd('/') + "/";
            await Service.RenameAsync(bucket.Name, item.Key, destination);
            await RefreshObjectsCoreAsync();
            Status = Localization.Format("Status.Renamed", item.DisplayName, newName);
        });
    }

    public async Task RestoreSelectionAsync(int days, string tier)
    {
        var files = SelectedObjects.Where(item => !item.IsFolder).ToList();
        await RunBusyAsync(async () =>
        {
            foreach (var item in files) await Service.RestoreObjectAsync(SelectedBucket!.Name, item.Key, days, tier);
            Status = Localization.Format("Status.RestoreRequested", files.Count);
        });
    }

    public string PresignSelection(TimeSpan lifetime)
    {
        var item = SelectedObjects.FirstOrDefault(item => !item.IsFolder)
            ?? throw new InvalidOperationException(Localization.Get("Status.SelectFile"));
        return Service.GetPresignedUrl(SelectedBucket!.Name, item.Key, lifetime, item.VersionId);
    }

    public void Synchronize(SyncOptions options) => StartTransfer(
        Localization.Format("Transfer.Synchronize", Localization.Get(options.Direction switch
        {
            SyncDirection.Upload => "Dialog.Upload",
            SyncDirection.Download => "Dialog.Download",
            _ => "Dialog.TwoWay"
        })), Localization.Get("Transfer.Sync"), async (service, progress, ct) =>
        {
            await service.SynchronizeAsync(options, progress, ct);
        });

    public async Task ExportCsvAsync(string destination)
    {
        await RunBusyAsync(async () =>
        {
            await Service.ExportObjectsCsvAsync(SelectedBucket!.Name, CurrentPrefix, destination);
            Status = Localization.Format("Status.Exported", destination);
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
    partial void OnSelectedCountChanged(int value) => OnPropertyChanged(nameof(SelectedCountText));

    public void SetSelection(IEnumerable<ObjectItem> items)
    {
        var snapshot = items.ToList();
        SelectedObjects.Clear();
        SelectedObjects.AddRange(snapshot);
        SelectedCount = SelectedObjects.Count;
    }

    private void ApplyLanguage(string language)
    {
        var option = Languages.FirstOrDefault(item => item.Code == language)
            ?? Languages.First(item => item.Code == (language.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
                ? Localization.Chinese
                : Localization.English));
        SelectedLanguage = option;
        OnPropertyChanged(nameof(SelectedLanguage));
        Localization.SetLanguage(option.Code);
        RefreshLocalizedText();
        if (!_languageReady && SelectedProfile is null) Status = Localization.Get("Status.AddConnection");
    }

    private void RefreshLocalizedText()
    {
        if (IsBucketView) PageTitle = Localization.Get("Main.Buckets");
        if (_connectedProfile is null) RegionLabel = Localization.Get("Status.NoConnection");
        OnPropertyChanged(nameof(LocationText));
        OnPropertyChanged(nameof(ResultSummary));
        OnPropertyChanged(nameof(SelectedCountText));
    }

    /// <summary>
    /// Lists the target location first and only then switches bucket/prefix, so a busy or failed
    /// load never leaves the previous listing on screen while operations target the new location.
    /// </summary>
    private async Task NavigateAsync(BucketItem bucket, string prefix)
    {
        await RunBusyAsync(async () =>
        {
            var page = await Service.ListObjectsAsync(bucket.Name, prefix);
            SelectedBucket = bucket;
            IsBucketView = false;
            PageTitle = bucket.Name;
            CurrentPrefix = prefix;
            SetSelection([]);
            ApplyFirstPage(page);
            Status = Localization.Format("Status.LoadedObjects", _allObjects.Count, bucket.Name);
            NotifyNavigation();
        });
    }

    private void NotifyNavigation()
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoUp));
        OnPropertyChanged(nameof(LocationText));
        OnPropertyChanged(nameof(ResultSummary));
    }

    private async Task RefreshBucketsCoreAsync() => ApplyBuckets(await Service.ListBucketsAsync());

    private void ApplyBuckets(IReadOnlyList<BucketItem> buckets)
    {
        _allBuckets.Clear();
        _allBuckets.AddRange(buckets);
        IsBucketView = true;
        PageTitle = Localization.Get("Main.Buckets");
        FilterBuckets();
        NotifyNavigation();
    }

    private async Task RefreshObjectsCoreAsync() =>
        ApplyFirstPage(await Service.ListObjectsAsync(SelectedBucket!.Name, CurrentPrefix));

    private void ApplyFirstPage(ObjectPage page)
    {
        ApplyPage(page);
        _pageTokens.Clear();
        _pageTokens.Add("");
        OnPropertyChanged(nameof(CanGoPreviousPage));
    }

    private void ApplyPage(ObjectPage page)
    {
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

    /// <returns><see langword="true"/> when the action ran and completed successfully.</returns>
    private async Task<bool> RunBusyAsync(Func<Task> action)
    {
        if (IsBusy) return false;
        IsBusy = true;
        Error = "";
        try
        {
            await action();
            return true;
        }
        catch (Exception error)
        {
            Error = S3Error.Describe(error);
            Status = Localization.Get("Status.OperationFailed");
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void StartTransfer(
        string title, string direction, Func<S3Service, IProgress<TransferProgress>, CancellationToken, Task> action)
    {
        if (_service is not { } service)
        {
            Error = Localization.Get("Status.ConnectFirst");
            return;
        }
        var item = new TransferItem
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = title,
            Direction = direction
        };
        Transfers.Insert(0, item);
        item.Status = Localization.Get("Transfer.Running");
        AcquireLease(service);
        // Reports arrive on worker threads (and multipart upload events may arrive out of order):
        // marshal them to the UI thread, never move the bar backwards, and ignore late reports.
        var progress = new InlineProgress<TransferProgress>(value => Dispatcher.UIThread.Post(() =>
        {
            if (!item.IsRunning) return;
            var percent = value.TotalBytes > 0 ? Math.Min(100d, value.BytesDone * 100d / value.TotalBytes) : 0;
            if (percent > item.Progress) item.Progress = percent;
            item.Detail = value.Detail;
        }));
        _ = Task.Run(async () =>
        {
            try
            {
                await action(service, progress, item.Cancellation.Token);
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    item.Progress = 100;
                    item.Status = Localization.Get("Transfer.Completed");
                    item.IsCompleted = true;
                    if (!IsBucketView && SelectedBucket is not null && !IsBusy && ReferenceEquals(_service, service))
                        await RefreshObjectsAsync();
                });
            }
            catch (OperationCanceledException) when (item.Cancellation.IsCancellationRequested)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    item.Status = Localization.Get("Transfer.Cancelled");
                    item.IsFaulted = true;
                });
            }
            catch (Exception error)
            {
                var message = S3Error.Describe(error);
                Dispatcher.UIThread.Post(() =>
                {
                    item.Status = Localization.Get("Transfer.Failed");
                    item.Detail = message;
                    item.IsFaulted = true;
                });
            }
            finally
            {
                ReleaseLease(service);
            }
        });
    }

    private void AcquireLease(S3Service service)
    {
        lock (_leaseGate) _leases[service] = _leases.GetValueOrDefault(service) + 1;
    }

    private void ReleaseLease(S3Service service)
    {
        var dispose = false;
        lock (_leaseGate)
        {
            var remaining = _leases.GetValueOrDefault(service) - 1;
            if (remaining > 0)
            {
                _leases[service] = remaining;
            }
            else
            {
                _leases.Remove(service);
                dispose = _retired.Remove(service);
            }
        }
        if (dispose) service.Dispose();
    }

    private void RetireService(S3Service service)
    {
        lock (_leaseGate)
        {
            if (_leases.ContainsKey(service))
            {
                _retired.Add(service);
                return;
            }
        }
        service.Dispose();
    }

    private void ReplaceService(S3Service? service, ConnectionProfile? profile)
    {
        var previous = _service;
        _service = service;
        _connectedProfile = profile;
        OnPropertyChanged(nameof(ConnectedProfile));
        if (previous is not null && !ReferenceEquals(previous, service)) RetireService(previous);
    }

    private void Disconnect()
    {
        ReplaceService(null, null);
        ResetBrowser();
    }

    private void ResetNavigation()
    {
        SelectedBucket = null;
        CurrentPrefix = "";
        _allObjects.Clear();
        Objects.Clear();
        _pageTokens.Clear();
        NextPageToken = null;
        HasNextPage = false;
        SetSelection([]);
        OnPropertyChanged(nameof(CanGoPreviousPage));
    }

    private void ResetBrowser()
    {
        ResetNavigation();
        _allBuckets.Clear();
        Buckets.Clear();
        IsBucketView = true;
        PageTitle = Localization.Get("Main.Buckets");
        RegionLabel = Localization.Get("Status.NoConnection");
        Status = Localization.Get("Status.AddConnection");
        NotifyNavigation();
    }

    public void Dispose()
    {
        foreach (var transfer in Transfers) transfer.Cancellation.Cancel();
        ReplaceService(null, null);
    }
}
