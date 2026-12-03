using System.Security.Cryptography;
using System.Text.Json;
using S3Viewer.Models;

namespace S3Viewer.Services;

public sealed class ProfileStore
{
    private readonly string _path;
    private readonly ISecretProtector _secrets;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly JsonSerializerOptions _json = new() { WriteIndented = true };
    private bool _writesBlocked;

    public ProfileStore(string? path = null, ISecretProtector? secretProtector = null)
    {
        _path = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "S3Viewer", "connections.json");
        _secrets = secretProtector ?? SecretProtector.Create();
    }

    public async Task<IReadOnlyList<ConnectionProfile>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(_path)) return [];
            List<ConnectionProfile> profiles;
            try
            {
                await using var stream = File.OpenRead(_path);
                profiles = await JsonSerializer.DeserializeAsync<List<ConnectionProfile>>(stream, _json, cancellationToken) ?? [];
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // The caller starts with an empty list after a failure; preserve the unreadable file
                // so the next save cannot silently destroy every stored connection.
                throw new InvalidDataException(PreserveUnreadableFile(error), error);
            }
            foreach (var profile in profiles)
            {
                // One profile that cannot be decrypted (copied from another account or machine)
                // must not prevent the remaining connections from loading.
                try
                {
                    if (!string.IsNullOrWhiteSpace(profile.EncryptedSecret))
                        profile.SecretAccessKey = await _secrets.UnprotectAsync(profile.EncryptedSecret, cancellationToken);
                    if (!string.IsNullOrWhiteSpace(profile.EncryptedSessionToken))
                        profile.SessionToken = await _secrets.UnprotectAsync(profile.EncryptedSessionToken, cancellationToken);
                }
                catch (Exception error) when (error is CryptographicException or FormatException)
                {
                    profile.SecretAccessKey = "";
                    profile.SessionToken = "";
                    profile.CredentialsUnavailable = true;
                }
            }
            _writesBlocked = false;
            return profiles;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(IEnumerable<ConnectionProfile> profiles, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_writesBlocked) throw new InvalidOperationException(Localization.Get("Validation.ProfilesWriteBlocked"));
            var snapshot = new List<ConnectionProfile>();
            foreach (var profile in profiles)
            {
                var clone = profile.Clone();
                var keepStored = profile.CredentialsUnavailable && string.IsNullOrEmpty(profile.SecretAccessKey);
                clone.EncryptedSecret = keepStored
                    ? profile.EncryptedSecret
                    : await _secrets.ProtectAsync(profile.SecretAccessKey, profile.EncryptedSecret, cancellationToken);
                clone.EncryptedSessionToken = keepStored
                    ? profile.EncryptedSessionToken
                    : await _secrets.ProtectAsync(profile.SessionToken, profile.EncryptedSessionToken, cancellationToken);
                snapshot.Add(clone);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = _path + ".tmp";
            await using (var stream = File.Create(temporary))
            {
                await JsonSerializer.SerializeAsync(stream, snapshot, _json, cancellationToken);
            }
            File.Move(temporary, _path, true);
        }
        finally
        {
            _gate.Release();
        }
    }

    private string PreserveUnreadableFile(Exception error)
    {
        var backup = $"{_path}.unreadable-{DateTime.Now:yyyyMMddHHmmss}.bak";
        try
        {
            File.Copy(_path, backup, true);
            return Localization.Format("Validation.ProfilesBackedUp", backup, error.Message);
        }
        catch (Exception backupError) when (backupError is IOException or UnauthorizedAccessException)
        {
            _writesBlocked = true;
            return Localization.Format("Validation.ProfilesUnreadable", error.Message);
        }
    }
}
