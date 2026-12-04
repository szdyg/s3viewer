using System.Net;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Transfer;
using S3Viewer.Models;

namespace S3Viewer.Services;

public sealed record TransferProgress(long BytesDone, long TotalBytes, string Detail);
public sealed record ObjectMetadataModel(
    string Key,
    long ContentLength,
    string ContentType,
    string CacheControl,
    string ContentDisposition,
    string ContentEncoding,
    string ContentLanguage,
    string WebsiteRedirectLocation,
    string StorageClass,
    string ETag,
    DateTimeOffset? LastModified,
    DateTimeOffset? Expires,
    IReadOnlyDictionary<string, string> Metadata);

public sealed partial class S3Service : IDisposable
{
    private readonly IAmazonS3 _client;
    private readonly bool _ownsClient;

    public S3Service(ConnectionProfile profile, IS3ClientFactory factory)
        : this(factory.Create(profile), true)
    {
    }

    public S3Service(IAmazonS3 client, bool ownsClient = false)
    {
        _client = client;
        _ownsClient = ownsClient;
    }

    public async Task<IReadOnlyList<BucketItem>> ListBucketsAsync(CancellationToken ct = default)
    {
        var response = await _client.ListBucketsAsync(ct);
        return response.Buckets
            .Select(bucket => new BucketItem(bucket.BucketName, ToDateTimeOffset(bucket.CreationDate)))
            .OrderBy(bucket => bucket.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task CreateBucketAsync(string name, string region, bool customEndpoint, CancellationToken ct = default)
    {
        ValidateBucketName(name);
        var request = new PutBucketRequest { BucketName = name, UseClientRegion = true };
        if (!customEndpoint && !string.IsNullOrWhiteSpace(region) &&
            !region.Equals("us-east-1", StringComparison.OrdinalIgnoreCase))
            request.PutBucketConfiguration = new PutBucketConfiguration { LocationConstraint = region };
        await _client.PutBucketAsync(request, ct);
    }

    public async Task DeleteBucketAsync(string bucket, CancellationToken ct = default)
    {
        await _client.DeleteBucketAsync(bucket, ct);
    }

    public async Task<ObjectPage> ListObjectsAsync(
        string bucket, string? prefix = null, string? continuationToken = null,
        int maxKeys = 100, CancellationToken ct = default)
    {
        var normalized = S3Path.NormalizePrefix(prefix);
        var response = await _client.ListObjectsV2Async(new ListObjectsV2Request
        {
            BucketName = bucket,
            Prefix = normalized,
            Delimiter = "/",
            ContinuationToken = continuationToken,
            MaxKeys = maxKeys,
            FetchOwner = true
        }, ct);

        var folders = response.CommonPrefixes.Select(folder => new ObjectItem
        {
            Key = folder,
            DisplayName = folder[normalized.Length..].TrimEnd('/'),
            IsFolder = true
        });
        var files = response.S3Objects
            .Where(item => !item.Key.Equals(normalized, StringComparison.Ordinal))
            .Select(item => new ObjectItem
            {
                Key = item.Key,
                DisplayName = item.Key[normalized.Length..],
                Size = item.Size,
                LastModified = ToDateTimeOffset(item.LastModified),
                ETag = item.ETag?.Trim('"') ?? "",
                StorageClass = item.StorageClass?.Value ?? "",
                Owner = item.Owner?.DisplayName ?? ""
            });
        return new ObjectPage(folders.Concat(files).ToList(), response.NextContinuationToken, response.IsTruncated);
    }

    public async Task<IReadOnlyList<ObjectItem>> ListAllObjectsAsync(
        string bucket, string? prefix = null, CancellationToken ct = default)
    {
        var normalized = S3Path.NormalizePrefix(prefix);
        var results = new List<ObjectItem>();
        string? token = null;
        do
        {
            var response = await _client.ListObjectsV2Async(new ListObjectsV2Request
            {
                BucketName = bucket,
                Prefix = normalized,
                ContinuationToken = token,
                MaxKeys = 1000,
                FetchOwner = true
            }, ct);
            results.AddRange(response.S3Objects.Select(item => new ObjectItem
            {
                Key = item.Key,
                DisplayName = item.Key,
                Size = item.Size,
                LastModified = ToDateTimeOffset(item.LastModified),
                ETag = item.ETag?.Trim('"') ?? "",
                StorageClass = item.StorageClass?.Value ?? "",
                Owner = item.Owner?.DisplayName ?? ""
            }));
            token = response.IsTruncated ? response.NextContinuationToken : null;
        } while (token is not null);
        return results;
    }

    public async Task CreateFolderAsync(string bucket, string? prefix, string name, CancellationToken ct = default)
    {
        var key = S3Path.Combine(prefix, name).TrimEnd('/') + "/";
        await _client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            ContentBody = "",
            ContentType = "application/x-directory"
        }, ct);
    }

    public async Task UploadFileAsync(
        string sourcePath, string bucket, string key,
        IProgress<TransferProgress>? progress = null, CancellationToken ct = default)
    {
        var length = new FileInfo(sourcePath).Length;
        using var transfer = new TransferUtility(_client);
        var request = new TransferUtilityUploadRequest
        {
            BucketName = bucket,
            Key = key,
            FilePath = sourcePath,
            DisablePayloadSigning = false
        };
        request.UploadProgressEvent += (_, args) => progress?.Report(
            new TransferProgress(args.TransferredBytes, length, Path.GetFileName(sourcePath)));
        await transfer.UploadAsync(request, ct);
        progress?.Report(new TransferProgress(length, length, Path.GetFileName(sourcePath)));
    }

    public async Task UploadFilesAsync(
        IReadOnlyList<string> sourcePaths, string bucket, string? prefix,
        IProgress<TransferProgress>? progress = null, CancellationToken ct = default)
    {
        var normalized = S3Path.NormalizePrefix(prefix);
        var total = sourcePaths.Sum(path => new FileInfo(path).Length);
        long completed = 0;
        foreach (var path in sourcePaths)
        {
            ct.ThrowIfCancellationRequested();
            var length = new FileInfo(path).Length;
            var offset = completed;
            var child = new InlineProgress<TransferProgress>(value => progress?.Report(
                new TransferProgress(offset + value.BytesDone, total, value.Detail)));
            await UploadFileAsync(path, bucket, S3Path.Combine(normalized, Path.GetFileName(path)), child, ct);
            completed += length;
        }
    }

    public async Task UploadDirectoryAsync(
        string sourceDirectory, string bucket, string? prefix,
        IProgress<TransferProgress>? progress = null, CancellationToken ct = default)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceDirectory));
        // Keep the folder itself in the key ("photos/a.jpg"), like a file-manager upload; otherwise
        // two folders containing the same file name silently overwrite each other.
        var folderName = Path.GetFileName(root);
        var destination = folderName.Length == 0 ? S3Path.NormalizePrefix(prefix) : S3Path.Combine(prefix, folderName) + "/";
        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToList();
        var total = files.Sum(path => new FileInfo(path).Length);
        long completed = 0;
        foreach (var path in files)
        {
            ct.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            var length = new FileInfo(path).Length;
            var offset = completed;
            var child = new InlineProgress<TransferProgress>(value => progress?.Report(
                new TransferProgress(offset + value.BytesDone, total, value.Detail)));
            await UploadFileAsync(path, bucket, S3Path.Combine(destination, relative), child, ct);
            completed += length;
        }
    }

    public async Task DownloadObjectAsync(
        string bucket, string key, string destinationPath, string? versionId = null,
        IProgress<TransferProgress>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        var request = new GetObjectRequest { BucketName = bucket, Key = key };
        if (!string.IsNullOrWhiteSpace(versionId)) request.VersionId = versionId;
        using var response = await _client.GetObjectAsync(request, ct);
        var total = response.ContentLength;
        // Write to a sibling temporary file so a failed or cancelled download never leaves a
        // truncated file with a fresh timestamp at the destination (which sync would upload).
        var temporary = destinationPath + $".{Guid.NewGuid():N}.s3viewer-partial";
        try
        {
            await using (var input = response.ResponseStream)
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                var buffer = new byte[81920];
                long done = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    done += read;
                    progress?.Report(new TransferProgress(done, total, Path.GetFileName(destinationPath)));
                }
            }
            if (ToDateTimeOffset(response.LastModified) is { } modified) File.SetLastWriteTimeUtc(temporary, modified.UtcDateTime);
            File.Move(temporary, destinationPath, true);
        }
        catch
        {
            try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    public async Task DownloadObjectsAsync(
        string bucket, IReadOnlyList<string> keys, string destinationDirectory, string? basePrefix = null,
        IProgress<TransferProgress>? progress = null, CancellationToken ct = default)
    {
        var expanded = await ExpandKeysAsync(bucket, keys, ct);
        // Resolve every local path before transferring anything so unsafe keys and keys that
        // collide on the case-insensitive Windows file system fail fast instead of overwriting.
        // Paths are relative to basePrefix (the folder being browsed), not the bucket root.
        var plan = new List<(ObjectItem Item, string Path)>();
        var claimed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in expanded)
        {
            var relative = basePrefix is null ? item.Key : S3Path.ReplacePrefix(item.Key, basePrefix, "");
            if (relative.Length == 0) continue; // The base folder's own marker is the destination itself.
            var path = S3Path.SafeLocalPath(destinationDirectory, relative);
            var normalizedPath = Path.TrimEndingDirectorySeparator(path);
            if (!claimed.TryAdd(normalizedPath, item.Key))
                throw new InvalidOperationException(Localization.Format("Validation.LocalPathConflict", claimed[normalizedPath], item.Key));
            plan.Add((item, path));
        }
        ValidateLocalLayout(destinationDirectory,
            plan.Select(entry => (entry.Item.Key, entry.Path, S3Path.IsFolderMarker(entry.Item.Key))).ToList());

        var total = expanded.Sum(item => item.Size ?? 0);
        long completed = 0;
        foreach (var (item, path) in plan)
        {
            ct.ThrowIfCancellationRequested();
            if (S3Path.IsFolderMarker(item.Key))
            {
                // Folder markers ("a/b/") are zero-byte placeholders; recreate them as directories.
                Directory.CreateDirectory(path);
                continue;
            }
            var length = item.Size ?? 0;
            var offset = completed;
            var child = new InlineProgress<TransferProgress>(value => progress?.Report(
                new TransferProgress(offset + value.BytesDone, total, value.Detail)));
            await DownloadObjectAsync(bucket, item.Key, path, progress: child, ct: ct);
            completed += length;
        }
    }

    public async Task DeleteObjectsAsync(
        string bucket, IReadOnlyList<string> keys, CancellationToken ct = default)
    {
        var expanded = await ExpandKeysAsync(bucket, keys, ct);
        await DeleteVersionsAsync(bucket, expanded.Select(item => (item.Key, (string?)null)).ToList(), ct);
    }

    public async Task DeleteVersionsAsync(
        string bucket, IReadOnlyList<(string Key, string? VersionId)> keys, CancellationToken ct = default)
    {
        foreach (var chunk in keys.Chunk(1000))
        {
            var response = await _client.DeleteObjectsAsync(new DeleteObjectsRequest
            {
                BucketName = bucket,
                Quiet = true,
                // An empty VersionId is serialized as <VersionId /> by the SDK; only send real IDs.
                Objects = chunk.Select(item => new KeyVersion
                {
                    Key = item.Key,
                    VersionId = string.IsNullOrEmpty(item.VersionId) ? null : item.VersionId
                }).ToList()
            }, ct);
            if (response.DeleteErrors.Count > 0)
                throw new AmazonS3Exception(string.Join("; ", response.DeleteErrors.Select(error => $"{error.Key}: {error.Code} {error.Message}")));
        }
    }

    public async Task CopyObjectsAsync(
        string sourceBucket, IReadOnlyList<string> keys, string? sourcePrefix,
        string destinationBucket, string destinationPrefix, bool deleteSource,
        IProgress<TransferProgress>? progress = null, CancellationToken ct = default)
    {
        var expanded = await ExpandKeysAsync(sourceBucket, keys, ct);
        var plan = expanded
            .Select(item => (Item: item, DestinationKey: S3Path.ReplacePrefix(item.Key, sourcePrefix ?? "", destinationPrefix)))
            .ToList();
        if (sourceBucket.Equals(destinationBucket, StringComparison.Ordinal))
        {
            // Copying an object onto itself and then deleting the "source" would destroy it on
            // services that accept self-copies, so reject the whole operation before touching data.
            if (plan.FirstOrDefault(entry => entry.Item.Key.Equals(entry.DestinationKey, StringComparison.Ordinal)) is { Item: not null } same)
                throw new InvalidOperationException(Localization.Format("Validation.SameSourceDestination", same.Item.Key));
            // A folder copied into itself (or one of its own sub-folders) re-reads keys that earlier
            // steps already overwrote, so later objects receive the wrong content.
            foreach (var key in keys.Where(key => key.Length == 0 || S3Path.IsFolderMarker(key)))
            {
                var destinationRoot = S3Path.ReplacePrefix(key, sourcePrefix ?? "", destinationPrefix);
                if (destinationRoot.StartsWith(key, StringComparison.Ordinal))
                    throw new InvalidOperationException(Localization.Format("Validation.DestinationInsideSource", key, destinationRoot));
            }
            // Any destination that is also a pending source would be overwritten before it is read.
            var sources = plan.Select(entry => entry.Item.Key).ToHashSet(StringComparer.Ordinal);
            if (plan.FirstOrDefault(entry => sources.Contains(entry.DestinationKey)) is { Item: not null } overlap)
                throw new InvalidOperationException(Localization.Format("Validation.DestinationOverlapsSource", overlap.Item.Key, overlap.DestinationKey));
        }

        var total = expanded.Sum(item => item.Size ?? 0);
        long completed = 0;
        foreach (var (item, destinationKey) in plan)
        {
            ct.ThrowIfCancellationRequested();
            await CopyObjectAsync(sourceBucket, item.Key, destinationBucket, destinationKey, ct: ct);
            completed += item.Size ?? 0;
            progress?.Report(new TransferProgress(completed, total, item.Key));
            if (deleteSource)
                await DeleteVersionsAsync(sourceBucket, [(item.Key, null)], ct);
        }
    }

    public async Task<bool> ObjectExistsAsync(string bucket, string key, CancellationToken ct = default)
    {
        try
        {
            await _client.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key }, ct);
            return true;
        }
        catch (AmazonS3Exception error) when (error.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    public async Task<bool> PrefixHasObjectsAsync(string bucket, string prefix, CancellationToken ct = default)
    {
        var response = await _client.ListObjectsV2Async(new ListObjectsV2Request
        {
            BucketName = bucket,
            Prefix = S3Path.NormalizePrefix(prefix),
            MaxKeys = 1
        }, ct);
        return response.S3Objects.Count > 0;
    }

    public async Task RenameAsync(string bucket, string sourceKey, string destinationKey, CancellationToken ct = default)
    {
        if (sourceKey.Equals(destinationKey, StringComparison.Ordinal))
            throw new InvalidOperationException(Localization.Format("Validation.SameSourceDestination", sourceKey));
        var isFolder = S3Path.IsFolderMarker(sourceKey);
        var exists = isFolder
            ? await PrefixHasObjectsAsync(bucket, destinationKey, ct)
            : await ObjectExistsAsync(bucket, destinationKey, ct);
        if (exists) throw new InvalidOperationException(Localization.Format("Validation.DestinationExists", destinationKey));
        if (isFolder)
        {
            await CopyObjectsAsync(bucket, [sourceKey], sourceKey, bucket, destinationKey, true, ct: ct);
        }
        else
        {
            await CopyObjectAsync(bucket, sourceKey, bucket, destinationKey, ct: ct);
            await DeleteVersionsAsync(bucket, [(sourceKey, null)], ct);
        }
    }

    public async Task CopyObjectAsync(
        string sourceBucket, string sourceKey, string destinationBucket, string destinationKey,
        string? sourceVersionId = null, string? storageClass = null, CancellationToken ct = default)
    {
        var metadata = await _client.GetObjectMetadataAsync(new GetObjectMetadataRequest
        {
            BucketName = sourceBucket,
            Key = sourceKey,
            VersionId = sourceVersionId
        }, ct);
        // CopyObject defaults the destination to STANDARD; keep the source class unless overridden.
        var targetClass = !string.IsNullOrWhiteSpace(storageClass)
            ? new S3StorageClass(storageClass)
            : string.IsNullOrWhiteSpace(metadata.StorageClass?.Value) ? null : metadata.StorageClass;
        const long singleCopyLimit = 5L * 1024 * 1024 * 1024;
        if (metadata.ContentLength <= singleCopyLimit)
        {
            var request = new CopyObjectRequest
            {
                SourceBucket = sourceBucket,
                SourceKey = sourceKey,
                SourceVersionId = sourceVersionId,
                DestinationBucket = destinationBucket,
                DestinationKey = destinationKey
            };
            if (targetClass is not null) request.StorageClass = targetClass;
            await _client.CopyObjectAsync(request, ct);
            return;
        }

        // Multipart copies do not inherit anything from the source, so carry over the same
        // headers, user metadata, and tags that a single CopyObject would have copied.
        var initiate = new InitiateMultipartUploadRequest
        {
            BucketName = destinationBucket,
            Key = destinationKey,
            ContentType = metadata.Headers.ContentType,
            WebsiteRedirectLocation = metadata.WebsiteRedirectLocation
        };
        if (targetClass is not null) initiate.StorageClass = targetClass;
        if (!string.IsNullOrEmpty(metadata.Headers.CacheControl)) initiate.Headers.CacheControl = metadata.Headers.CacheControl;
        if (!string.IsNullOrEmpty(metadata.Headers.ContentDisposition)) initiate.Headers.ContentDisposition = metadata.Headers.ContentDisposition;
        if (!string.IsNullOrEmpty(metadata.Headers.ContentEncoding)) initiate.Headers.ContentEncoding = metadata.Headers.ContentEncoding;
        if (!string.IsNullOrEmpty(metadata.Headers["Content-Language"])) initiate.Headers["Content-Language"] = metadata.Headers["Content-Language"];
        if (!string.IsNullOrEmpty(metadata.ExpiresString)) initiate.Headers["Expires"] = metadata.ExpiresString;
        foreach (var name in metadata.Metadata.Keys) initiate.Metadata[name] = metadata.Metadata[name];
        var tags = await GetSourceTagsAsync(sourceBucket, sourceKey, sourceVersionId, ct);
        if (tags.Count > 0) initiate.TagSet = tags;

        var initiated = await _client.InitiateMultipartUploadAsync(initiate, ct);
        try
        {
            var partSize = Math.Max(100L * 1024 * 1024, (metadata.ContentLength + 9999) / 10000);
            var etags = new List<PartETag>();
            var partNumber = 1;
            for (long start = 0; start < metadata.ContentLength; start += partSize, partNumber++)
            {
                var end = Math.Min(start + partSize - 1, metadata.ContentLength - 1);
                var response = await _client.CopyPartAsync(new CopyPartRequest
                {
                    SourceBucket = sourceBucket,
                    SourceKey = sourceKey,
                    SourceVersionId = sourceVersionId,
                    DestinationBucket = destinationBucket,
                    DestinationKey = destinationKey,
                    UploadId = initiated.UploadId,
                    PartNumber = partNumber,
                    FirstByte = start,
                    LastByte = end
                }, ct);
                etags.Add(new PartETag(partNumber, response.ETag));
            }
            await _client.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
            {
                BucketName = destinationBucket,
                Key = destinationKey,
                UploadId = initiated.UploadId,
                PartETags = etags
            }, ct);
        }
        catch
        {
            // Use CancellationToken.None: when the copy was cancelled, ct is already cancelled and
            // would skip the abort, leaving billable orphaned parts behind.
            try
            {
                await _client.AbortMultipartUploadAsync(destinationBucket, destinationKey, initiated.UploadId, CancellationToken.None);
            }
            catch (AmazonServiceException)
            {
                // Preserve the original failure; the upload stays visible in the multipart dialog.
            }
            throw;
        }
    }

    private async Task<List<Tag>> GetSourceTagsAsync(string bucket, string key, string? versionId, CancellationToken ct)
    {
        try
        {
            var response = await _client.GetObjectTaggingAsync(new GetObjectTaggingRequest
            {
                BucketName = bucket,
                Key = key,
                VersionId = versionId
            }, ct);
            return response.Tagging ?? [];
        }
        catch (AmazonS3Exception error) when (error.StatusCode == HttpStatusCode.NotImplemented || error.ErrorCode == "NotImplemented")
        {
            // Some S3-compatible services do not implement object tagging.
            return [];
        }
    }

    public async Task<ObjectMetadataModel> GetObjectMetadataAsync(string bucket, string key, CancellationToken ct = default)
    {
        var response = await _client.GetObjectMetadataAsync(bucket, key, ct);
        var metadata = response.Metadata.Keys.ToDictionary(key => key, key => response.Metadata[key], StringComparer.OrdinalIgnoreCase);
        DateTimeOffset? expires = DateTimeOffset.TryParse(response.ExpiresString, out var parsedExpires)
            ? parsedExpires
            : null;
        return new ObjectMetadataModel(
            key, response.ContentLength, response.Headers.ContentType ?? "",
            response.Headers.CacheControl ?? "", response.Headers.ContentDisposition ?? "",
            response.Headers.ContentEncoding ?? "", response.Headers["Content-Language"] ?? "",
            response.WebsiteRedirectLocation ?? "", response.StorageClass?.Value ?? "",
            response.ETag?.Trim('"') ?? "", ToDateTimeOffset(response.LastModified), expires, metadata);
    }

    public async Task UpdateObjectMetadataAsync(
        string bucket, string key, ObjectMetadataModel value, string? expectedETag = null,
        string? storageClass = null, CancellationToken ct = default)
    {
        GetACLResponse? currentAcl = null;
        try
        {
            currentAcl = await _client.GetACLAsync(new GetACLRequest { BucketName = bucket, Key = key }, ct);
        }
        catch (AmazonS3Exception error) when (IsUnsupportedFeature(error))
        {
            // S3-compatible services without object ACLs have nothing to restore after the copy.
        }
        var current = await _client.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key }, ct);
#pragma warning disable CS0618 // CopyObject cannot carry a full ACL; restore it after a successful conditional copy.
        var request = new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = key,
            DestinationBucket = bucket,
            DestinationKey = key,
            MetadataDirective = S3MetadataDirective.REPLACE,
            ContentType = value.ContentType,
            WebsiteRedirectLocation = value.WebsiteRedirectLocation
        };
        request.Headers.CacheControl = value.CacheControl;
        request.Headers.ContentDisposition = value.ContentDisposition;
        request.Headers.ContentEncoding = value.ContentEncoding;
        request.Headers["Content-Language"] = value.ContentLanguage;
        request.Headers["Expires"] = value.Expires?.ToString("R");
        if (!string.IsNullOrWhiteSpace(expectedETag))
            request.ETagToMatch = expectedETag.StartsWith('"') ? expectedETag : $"\"{expectedETag}\"";
        if (!string.IsNullOrWhiteSpace(storageClass)) request.StorageClass = new S3StorageClass(storageClass);
        foreach (var pair in value.Metadata) request.Metadata[pair.Key] = pair.Value;
        // A self-copy is re-encrypted with the bucket default unless the current settings are
        // repeated, which would silently move an SSE-KMS object to a different key.
        var encryption = current.ServerSideEncryptionMethod;
        if (encryption is not null && !string.IsNullOrEmpty(encryption.Value) && encryption != ServerSideEncryptionMethod.None)
        {
            request.ServerSideEncryptionMethod = encryption;
            if (encryption == ServerSideEncryptionMethod.AWSKMS || encryption == ServerSideEncryptionMethod.AWSKMSDSSE)
            {
                request.ServerSideEncryptionKeyManagementServiceKeyId = current.ServerSideEncryptionKeyManagementServiceKeyId;
                if (current.BucketKeyEnabled) request.BucketKeyEnabled = true;
            }
        }
        await _client.CopyObjectAsync(request, ct);
        if (currentAcl is null) return;
        try
        {
            await _client.PutACLAsync(new PutACLRequest
            {
                BucketName = bucket,
                Key = key,
                AccessControlList = currentAcl.AccessControlList
            }, ct);
        }
        catch (AmazonS3Exception error) when (IsUnsupportedFeature(error))
        {
            // ACLs disabled (bucket-owner-enforced): the owner already has full control.
        }
#pragma warning restore CS0618
    }

    internal static bool IsUnsupportedFeature(AmazonS3Exception error) =>
        error.StatusCode == HttpStatusCode.NotImplemented ||
        error.ErrorCode is "NotImplemented" or "AccessControlListNotSupported";

    public async Task<IReadOnlyList<Tag>> GetObjectTagsAsync(string bucket, string key, CancellationToken ct = default)
    {
        var response = await _client.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key }, ct);
        return response.Tagging;
    }

    public Task PutObjectTagsAsync(string bucket, string key, IReadOnlyList<Tag> tags, CancellationToken ct = default) =>
        _client.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = bucket,
            Key = key,
            Tagging = new Tagging { TagSet = tags.ToList() }
        }, ct);

    public Task DeleteObjectTagsAsync(string bucket, string key, CancellationToken ct = default) =>
        _client.DeleteObjectTaggingAsync(new DeleteObjectTaggingRequest { BucketName = bucket, Key = key }, ct);

    public Task<IReadOnlyList<ObjectItem>> ListVersionsAsync(string bucket, string? prefix = null, CancellationToken ct = default) =>
        ListVersionsCoreAsync(bucket, S3Path.NormalizePrefix(prefix), null, ct);

    /// <summary>Lists every version of exactly one object key (not keys that merely share its prefix).</summary>
    public Task<IReadOnlyList<ObjectItem>> ListObjectVersionsAsync(string bucket, string key, CancellationToken ct = default) =>
        ListVersionsCoreAsync(bucket, key, key, ct);

    private async Task<IReadOnlyList<ObjectItem>> ListVersionsCoreAsync(
        string bucket, string prefix, string? exactKey, CancellationToken ct)
    {
        var results = new List<ObjectItem>();
        string? keyMarker = null;
        string? versionMarker = null;
        do
        {
            var response = await _client.ListVersionsAsync(new ListVersionsRequest
            {
                BucketName = bucket,
                Prefix = prefix,
                KeyMarker = keyMarker,
                VersionIdMarker = versionMarker,
                MaxKeys = 1000
            }, ct);
            results.AddRange(response.Versions
                .Where(item => exactKey is null || item.Key.Equals(exactKey, StringComparison.Ordinal))
                .Select(item => new ObjectItem
            {
                Key = item.Key,
                DisplayName = item.Key,
                Size = item.Size,
                LastModified = ToDateTimeOffset(item.LastModified),
                ETag = item.ETag?.Trim('"') ?? "",
                StorageClass = item.StorageClass?.Value ?? "",
                VersionId = item.VersionId,
                IsDeleteMarker = item.IsDeleteMarker,
                IsLatest = item.IsLatest,
                Owner = item.Owner?.DisplayName ?? ""
            }));
            keyMarker = response.IsTruncated ? response.NextKeyMarker : null;
            versionMarker = response.IsTruncated ? response.NextVersionIdMarker : null;
        } while (keyMarker is not null);
        return results.OrderByDescending(item => item.LastModified).ToList();
    }

    public Task RestoreVersionAsync(string bucket, string key, string versionId, CancellationToken ct = default) =>
        CopyObjectAsync(bucket, key, bucket, key, versionId, ct: ct);

    public string GetPresignedUrl(string bucket, string key, TimeSpan lifetime, string? versionId = null)
    {
        var request = new GetPreSignedUrlRequest
        {
            BucketName = bucket,
            Key = key,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.Add(lifetime),
            Protocol = UsesHttp() ? Protocol.HTTP : Protocol.HTTPS
        };
        if (!string.IsNullOrWhiteSpace(versionId)) request.VersionId = versionId;
        return _client.GetPreSignedURL(request);
    }

    public Task RestoreObjectAsync(string bucket, string key, int days, string tier, CancellationToken ct = default) =>
        _client.RestoreObjectAsync(new RestoreObjectRequest
        {
            BucketName = bucket,
            Key = key,
            Days = days,
            RetrievalTier = new GlacierJobTier(tier)
        }, ct);

    public async Task<ObjectLockRetention?> GetRetentionAsync(string bucket, string key, CancellationToken ct = default)
    {
        var response = await _client.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = key }, ct);
        return response.Retention;
    }

    public Task PutRetentionAsync(
        string bucket, string key, ObjectLockRetention retention, bool bypassGovernance, CancellationToken ct = default) =>
        _client.PutObjectRetentionAsync(new PutObjectRetentionRequest
        {
            BucketName = bucket,
            Key = key,
            Retention = retention,
            BypassGovernanceRetention = bypassGovernance
        }, ct);

    public async Task<ObjectLockLegalHold?> GetLegalHoldAsync(string bucket, string key, CancellationToken ct = default)
    {
        var response = await _client.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = bucket, Key = key }, ct);
        return response.LegalHold;
    }

    public Task PutLegalHoldAsync(string bucket, string key, bool enabled, CancellationToken ct = default) =>
        _client.PutObjectLegalHoldAsync(new PutObjectLegalHoldRequest
        {
            BucketName = bucket,
            Key = key,
            LegalHold = new ObjectLockLegalHold { Status = enabled ? ObjectLockLegalHoldStatus.On : ObjectLockLegalHoldStatus.Off }
        }, ct);

    public async Task<IReadOnlyList<MultipartUploadItem>> ListMultipartUploadsAsync(string bucket, CancellationToken ct = default)
    {
        var results = new List<MultipartUploadItem>();
        string? keyMarker = null;
        string? uploadMarker = null;
        do
        {
            var response = await _client.ListMultipartUploadsAsync(new ListMultipartUploadsRequest
            {
                BucketName = bucket,
                KeyMarker = keyMarker,
                UploadIdMarker = uploadMarker,
                MaxUploads = 1000
            }, ct);
            results.AddRange(response.MultipartUploads.Select(item => new MultipartUploadItem(
                item.Key, item.UploadId, ToDateTimeOffset(item.Initiated), item.StorageClass?.Value ?? "")));
            keyMarker = response.IsTruncated ? response.NextKeyMarker : null;
            uploadMarker = response.IsTruncated ? response.NextUploadIdMarker : null;
        } while (keyMarker is not null);
        return results;
    }

    public Task AbortMultipartUploadAsync(string bucket, string key, string uploadId, CancellationToken ct = default) =>
        _client.AbortMultipartUploadAsync(bucket, key, uploadId, ct);

    public async Task<int> SynchronizeAsync(
        SyncOptions options, IProgress<TransferProgress>? progress = null, CancellationToken ct = default)
    {
        var root = Path.GetFullPath(options.LocalDirectory);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        if (options.Direction == SyncDirection.TwoWay && options.DeleteMissing)
            throw new ArgumentException(Localization.Get("Validation.TwoWayDeleteMissing"), nameof(options));

        // Windows paths are case-insensitive, so both sides are matched case-insensitively.
        // Remote keys that differ only by case cannot be mapped to one local file safely.
        var local = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            if (path.EndsWith(".s3viewer-partial", StringComparison.OrdinalIgnoreCase)) continue;
            // Case-sensitive file systems (Linux) can hold "A.txt" and "a.txt" side by side.
            var relativePath = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (!local.TryAdd(relativePath, path))
                throw new InvalidOperationException(Localization.Format("Validation.SyncLocalCaseConflict", local[relativePath], path));
        }
        var remote = new Dictionary<string, ObjectItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in await ListAllObjectsAsync(options.Bucket, options.Prefix, ct))
        {
            if (S3Path.IsFolderMarker(item.Key)) continue;
            var relativeKey = S3Path.ReplacePrefix(item.Key, options.Prefix, "");
            if (!remote.TryAdd(relativeKey, item))
                throw new InvalidOperationException(Localization.Format("Validation.SyncCaseConflict", remote[relativeKey].Key, item.Key));
        }
        if (options.Direction != SyncDirection.Upload)
        {
            ValidateLocalLayout(root, remote
                .Select(pair => (pair.Value.Key, local.TryGetValue(pair.Key, out var existing) ? existing : S3Path.SafeLocalPath(root, pair.Key), false))
                .ToList());
        }
        var changes = 0;
        var candidates = local.Keys.Union(remote.Keys, StringComparer.OrdinalIgnoreCase).ToList();
        var total = candidates.Count;
        var index = 0;
        foreach (var relative in candidates)
        {
            ct.ThrowIfCancellationRequested();
            local.TryGetValue(relative, out var localPath);
            remote.TryGetValue(relative, out var remoteItem);
            var key = remoteItem?.Key ?? S3Path.Combine(options.Prefix, relative);
            var upload = localPath is not null && (remoteItem is null || ShouldUpload(localPath, remoteItem, options.CompareChecksum));
            var download = remoteItem is not null && (localPath is null || ShouldDownload(localPath, remoteItem, options.CompareChecksum));
            if (options.Direction == SyncDirection.Upload) download = false;
            if (options.Direction == SyncDirection.Download) upload = false;
            if (upload && download)
            {
                var localTime = File.GetLastWriteTimeUtc(localPath!);
                upload = localTime > remoteItem!.LastModified?.UtcDateTime;
                download = !upload;
            }
            if (upload)
            {
                var before = new FileInfo(localPath!);
                var (length, modified) = (before.Length, before.LastWriteTimeUtc);
                await UploadFileAsync(localPath!, options.Bucket, key, null, ct);
                await AlignUploadedTimestampAsync(localPath!, length, modified, options.Bucket, key, ct);
                changes++;
            }
            else if (download)
            {
                await DownloadObjectAsync(options.Bucket, key, localPath ?? S3Path.SafeLocalPath(root, relative), progress: null, ct: ct);
                changes++;
            }
            if (options.DeleteMissing && options.Direction == SyncDirection.Upload && localPath is null && remoteItem is not null)
            {
                await DeleteVersionsAsync(options.Bucket, [(remoteItem.Key, null)], ct);
                changes++;
            }
            if (options.DeleteMissing && options.Direction == SyncDirection.Download && localPath is not null && remoteItem is null)
            {
                File.Delete(localPath);
                changes++;
            }
            index++;
            progress?.Report(new TransferProgress(index, total, relative));
        }
        return changes;
    }

    /// <summary>
    /// The upload gives the object a LastModified later than the local file, so the next download
    /// or two-way sync would fetch the same bytes again. Align the local timestamp with the object,
    /// exactly as downloads do, unless the file changed while it was being uploaded.
    /// </summary>
    private async Task AlignUploadedTimestampAsync(
        string path, long length, DateTime modifiedUtc, string bucket, string key, CancellationToken ct)
    {
        DateTimeOffset? remoteModified;
        try
        {
            var response = await _client.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key }, ct);
            remoteModified = response is null ? null : ToDateTimeOffset(response.LastModified);
        }
        catch (AmazonS3Exception)
        {
            return; // Only an optimisation; the upload itself already succeeded.
        }
        var current = new FileInfo(path);
        if (remoteModified is { } value && current.Exists && current.Length == length && current.LastWriteTimeUtc == modifiedUtc)
            File.SetLastWriteTimeUtc(path, value.UtcDateTime);
    }

    public async Task ExportObjectsCsvAsync(string bucket, string? prefix, string destinationPath, CancellationToken ct = default)
    {
        var objects = await ListAllObjectsAsync(bucket, prefix, ct);
        await using var writer = new StreamWriter(destinationPath, false, new UTF8Encoding(true));
        await writer.WriteLineAsync("Key,Size,LastModifiedUtc,ETag,StorageClass,Owner");
        foreach (var item in objects)
        {
            var fields = new[]
            {
                item.Key, item.Size?.ToString() ?? "", item.LastModified?.UtcDateTime.ToString("O") ?? "",
                item.ETag, item.StorageClass, item.Owner
            };
            await writer.WriteLineAsync(string.Join(',', fields.Select(EscapeCsv)));
        }
    }

    private async Task<IReadOnlyList<ObjectItem>> ExpandKeysAsync(string bucket, IReadOnlyList<string> keys, CancellationToken ct)
    {
        var result = new List<ObjectItem>();
        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            if (key.Length == 0 || key.EndsWith('/'))
            {
                foreach (var item in await ListAllObjectsAsync(bucket, key, ct))
                    if (unique.Add(item.Key)) result.Add(item);
            }
            else if (unique.Add(key))
            {
                var metadata = await GetObjectMetadataAsync(bucket, key, ct);
                result.Add(new ObjectItem
                {
                    Key = key,
                    DisplayName = key,
                    Size = metadata.ContentLength,
                    LastModified = metadata.LastModified,
                    ETag = metadata.ETag,
                    StorageClass = metadata.StorageClass
                });
            }
        }
        return result;
    }

    /// <summary>
    /// Rejects plans where one object needs a path as a file while another needs it as a folder
    /// (keys "a" and "a/b"), or where the disk already holds the other kind, before anything is written.
    /// </summary>
    private static void ValidateLocalLayout(string root, IReadOnlyList<(string Key, string Path, bool IsDirectory)> entries)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var directories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, path, isDirectory) in entries)
        {
            var normalized = Path.TrimEndingDirectorySeparator(path);
            if (isDirectory) directories.TryAdd(normalized, key);
            else files.TryAdd(normalized, key);
            for (var parent = Path.GetDirectoryName(normalized);
                 parent is not null && parent.Length > fullRoot.Length;
                 parent = Path.GetDirectoryName(parent))
                directories.TryAdd(parent, key);
        }
        foreach (var (path, key) in files)
        {
            if (directories.TryGetValue(path, out var folderKey))
                throw new InvalidOperationException(Localization.Format("Validation.LocalFileFolderConflict", key, folderKey, path));
            if (Directory.Exists(path))
                throw new InvalidOperationException(Localization.Format("Validation.LocalPathIsFolder", key, path));
        }
        foreach (var (path, key) in directories)
        {
            if (File.Exists(path))
                throw new InvalidOperationException(Localization.Format("Validation.LocalPathIsFile", key, path));
        }
    }

    private static bool ShouldUpload(string path, ObjectItem remote, bool checksum)
    {
        var info = new FileInfo(path);
        if (info.Length != remote.Size) return true;
        if (checksum && !string.IsNullOrWhiteSpace(remote.ETag) && !remote.ETag.Contains('-'))
            return !ComputeMd5(path).Equals(remote.ETag, StringComparison.OrdinalIgnoreCase);
        return info.LastWriteTimeUtc > remote.LastModified?.UtcDateTime.AddSeconds(1);
    }

    private static bool ShouldDownload(string path, ObjectItem remote, bool checksum)
    {
        var info = new FileInfo(path);
        if (info.Length != remote.Size) return true;
        if (checksum && !string.IsNullOrWhiteSpace(remote.ETag) && !remote.ETag.Contains('-'))
            return !ComputeMd5(path).Equals(remote.ETag, StringComparison.OrdinalIgnoreCase);
        return remote.LastModified?.UtcDateTime > info.LastWriteTimeUtc.AddSeconds(1);
    }

    private static string ComputeMd5(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.MD5.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>
    /// Converts an SDK timestamp to UTC. AWSSDK v3 returns most timestamps as
    /// <see cref="DateTimeKind.Local"/>, so they must be converted, not relabelled.
    /// </summary>
    public static DateTimeOffset? ToDateTimeOffset(DateTime value) => value == default
        ? null
        : value.Kind switch
        {
            DateTimeKind.Utc => new DateTimeOffset(value, TimeSpan.Zero),
            DateTimeKind.Local => new DateTimeOffset(value.ToUniversalTime(), TimeSpan.Zero),
            _ => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc), TimeSpan.Zero)
        };

    private bool UsesHttp()
    {
        var config = _client.Config;
        if (config is null) return false;
        if (!string.IsNullOrWhiteSpace(config.ServiceURL) &&
            Uri.TryCreate(config.ServiceURL, UriKind.Absolute, out var serviceUrl))
            return serviceUrl.Scheme == Uri.UriSchemeHttp;
        return config.UseHttp;
    }


    // Object keys are attacker-controlled; a leading = + - @ (or tab/CR) would make spreadsheet
    // applications evaluate the cell as a formula, so such values are prefixed with an apostrophe.
    internal static string EscapeCsv(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r') value = "'" + value;
        return $"\"{value.Replace("\"", "\"\"")}\"";
    }

    private static void ValidateBucketName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length is < 3 or > 63 || name.Any(char.IsUpper) ||
            name.StartsWith('.') || name.EndsWith('.') || name.Contains("..") ||
            !name.All(character => char.IsLower(character) || char.IsDigit(character) || character is '-' or '.'))
            throw new ArgumentException(Localization.Get("Validation.BucketName"));
    }

    public void Dispose()
    {
        if (_ownsClient) _client.Dispose();
    }
}
