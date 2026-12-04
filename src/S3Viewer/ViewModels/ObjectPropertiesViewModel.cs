using System.Collections.ObjectModel;
using System.Globalization;
using Amazon.S3;
using Amazon.S3.Model;
using CommunityToolkit.Mvvm.ComponentModel;
using S3Viewer.Models;
using S3Viewer.Services;

namespace S3Viewer.ViewModels;

public sealed partial class ObjectPropertiesViewModel : ObservableObject
{
    private readonly S3Service _service;
    private readonly string _bucket;
    private ObjectMetadataModel? _metadata;
    // Lock settings as last read from S3; saving only sends what the user actually changed so a
    // Legal Hold toggle can never re-write (and, in COMPLIANCE mode, irreversibly extend) retention.
    private string _loadedRetentionMode = "";
    private string _loadedRetainUntil = "";
    private bool _loadedLegalHold;

    public string Key { get; }
    public ObservableCollection<ObjectItem> Versions { get; } = [];

    [ObservableProperty] private string _contentType = "";
    [ObservableProperty] private string _cacheControl = "";
    [ObservableProperty] private string _contentDisposition = "";
    [ObservableProperty] private string _contentEncoding = "";
    [ObservableProperty] private string _contentLanguage = "";
    [ObservableProperty] private string _websiteRedirect = "";
    [ObservableProperty] private string _storageClass = "";
    [ObservableProperty] private string _metadataText = "";
    [ObservableProperty] private string _tagsText = "";
    [ObservableProperty] private string _aclJson = "{}";
    [ObservableProperty] private string _retentionMode = "";
    [ObservableProperty] private string _retainUntil = "";
    [ObservableProperty] private bool _legalHold;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private ObjectItem? _selectedVersion;

    public ObjectPropertiesViewModel(S3Service service, string bucket, string key)
    {
        _service = service;
        _bucket = bucket;
        Key = key;
    }

    public async Task LoadAsync()
    {
        await RunAsync(async () =>
        {
            _metadata = await _service.GetObjectMetadataAsync(_bucket, Key);
            ContentType = _metadata.ContentType;
            CacheControl = _metadata.CacheControl;
            ContentDisposition = _metadata.ContentDisposition;
            ContentEncoding = _metadata.ContentEncoding;
            ContentLanguage = _metadata.ContentLanguage;
            WebsiteRedirect = _metadata.WebsiteRedirectLocation;
            StorageClass = _metadata.StorageClass;
            MetadataText = string.Join(Environment.NewLine, _metadata.Metadata.Select(pair => $"{pair.Key}={pair.Value}"));
            // S3-compatible services may implement neither object tagging nor ACLs; that must not
            // hide the metadata, lock settings, and versions that did load.
            try
            {
                var tags = await _service.GetObjectTagsAsync(_bucket, Key);
                TagsText = string.Join(Environment.NewLine, tags.Select(tag => $"{tag.Key}={tag.Value}"));
            }
            catch (AmazonS3Exception error) when (S3Service.IsUnsupportedFeature(error)) { }
            try { AclJson = await _service.GetObjectAclJsonAsync(_bucket, Key); }
            catch (AmazonS3Exception error) when (S3Service.IsUnsupportedFeature(error)) { }
            try
            {
                var retention = await _service.GetRetentionAsync(_bucket, Key);
                RetentionMode = retention?.Mode?.Value ?? "";
                // The SDK returns a local-kind DateTime; convert it rather than relabelling it as UTC.
                RetainUntil = retention is null ? "" : FormatUtc(S3Service.ToDateTimeOffset(retention.RetainUntilDate));
            }
            catch (Amazon.S3.AmazonS3Exception) { }
            try { LegalHold = (await _service.GetLegalHoldAsync(_bucket, Key))?.Status == ObjectLockLegalHoldStatus.On; }
            catch (Amazon.S3.AmazonS3Exception) { }
            _loadedRetentionMode = RetentionMode;
            _loadedRetainUntil = RetainUntil;
            _loadedLegalHold = LegalHold;
            Versions.Clear();
            foreach (var version in await _service.ListObjectVersionsAsync(_bucket, Key)) Versions.Add(version);
            Status = Localization.Get("Properties.Loaded");
        });
    }

    public async Task SaveMetadataAsync()
    {
        if (_metadata is null) return;
        await RunAsync(async () =>
        {
            var updated = _metadata with
            {
                ContentType = ContentType,
                CacheControl = CacheControl,
                ContentDisposition = ContentDisposition,
                ContentEncoding = ContentEncoding,
                ContentLanguage = ContentLanguage,
                WebsiteRedirectLocation = WebsiteRedirect,
                Metadata = ParsePairs(MetadataText)
            };
            await _service.UpdateObjectMetadataAsync(_bucket, Key, updated, _metadata.ETag, StorageClass);
            // The self-copy can change the ETag (multipart or SSE-KMS objects); refresh it so the
            // next save's If-Match precondition does not fail.
            _metadata = await _service.GetObjectMetadataAsync(_bucket, Key);
            Status = Localization.Get("Properties.MetadataSaved");
        });
    }

    public async Task SaveTagsAsync()
    {
        await RunAsync(async () =>
        {
            var tags = ParsePairs(TagsText).Select(pair => new Tag { Key = pair.Key, Value = pair.Value }).ToList();
            await _service.PutObjectTagsAsync(_bucket, Key, tags);
            Status = Localization.Get("Properties.TagsSaved");
        });
    }

    public async Task SaveAclAsync() => await RunAsync(async () =>
    {
        await _service.PutObjectAclJsonAsync(_bucket, Key, AclJson);
        Status = Localization.Get("Properties.AclSaved");
    });

    public async Task SaveLockAsync() => await RunAsync(async () =>
    {
        var mode = RetentionMode.Trim();
        var until = RetainUntil.Trim();
        var retentionChanged = !mode.Equals(_loadedRetentionMode, StringComparison.Ordinal) ||
            !until.Equals(_loadedRetainUntil, StringComparison.Ordinal);
        var legalHoldChanged = LegalHold != _loadedLegalHold;
        if (retentionChanged && mode.Length > 0)
        {
            if (!DateTimeOffset.TryParse(until, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
                throw new ArgumentException(Localization.Get("Validation.RetainUntilUtc"));
            await _service.PutRetentionAsync(_bucket, Key, new ObjectLockRetention
            {
                Mode = new ObjectLockRetentionMode(mode),
                RetainUntilDate = parsed.UtcDateTime
            }, false);
            _loadedRetentionMode = mode;
            _loadedRetainUntil = until;
        }
        if (legalHoldChanged)
        {
            await _service.PutLegalHoldAsync(_bucket, Key, LegalHold);
            _loadedLegalHold = LegalHold;
        }
        Status = Localization.Get(retentionChanged || legalHoldChanged ? "Properties.LockSaved" : "Properties.LockUnchanged");
    });

    private static string FormatUtc(DateTimeOffset? value) =>
        value?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) ?? "";

    public async Task RestoreVersionAsync(ObjectItem version) => await RunAsync(async () =>
    {
        await _service.RestoreVersionAsync(_bucket, Key, version.VersionId);
        Status = Localization.Format("Properties.RestoredVersion", version.VersionId);
    });

    private async Task RunAsync(Func<Task> action)
    {
        if (IsBusy) return;
        IsBusy = true;
        Error = "";
        try { await action(); }
        catch (Exception error) { Error = S3Error.Describe(error); Status = Localization.Get("Properties.Failed"); }
        finally { IsBusy = false; }
    }

    private static Dictionary<string, string> ParsePairs(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = raw.IndexOf('=');
            if (separator <= 0) throw new ArgumentException(Localization.Format("Validation.PairFormat", raw));
            result[raw[..separator].Trim()] = raw[(separator + 1)..].Trim();
        }
        return result;
    }
}
