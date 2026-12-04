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
            var snapshot = new List<(ConnectionProfile Profile, ConnectionProfile Clone)>();
            // References minted by this save; they are orphaned keychain entries if the file is not written.
            var created = new List<string>();
            try
            {
                foreach (var profile in profiles)
                {
                    var clone = profile.Clone();
                    var keepStored = profile.CredentialsUnavailable && string.IsNullOrEmpty(profile.SecretAccessKey);
                    clone.EncryptedSecret = keepStored
                        ? profile.EncryptedSecret
                        : await ProtectAsync(profile.SecretAccessKey, profile.EncryptedSecret, created, cancellationToken);
                    clone.EncryptedSessionToken = keepStored
                        ? profile.EncryptedSessionToken
                        : await ProtectAsync(profile.SessionToken, profile.EncryptedSessionToken, created, cancellationToken);
                    snapshot.Add((profile, clone));
                }

                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var temporary = _path + ".tmp";
                await using (var stream = File.Create(temporary))
                {
                    await JsonSerializer.SerializeAsync(stream, snapshot.Select(entry => entry.Clone).ToList(), _json, cancellationToken);
                }
                File.Move(temporary, _path, true);
            }
            catch
            {
                foreach (var reference in created) await TryDeleteSecretAsync(reference);
                throw;
            }

            // Keep the live profiles pointing at the stored references; otherwise every later save
            // mints a new keychain entry for them and a removed profile cannot find its secrets.
            foreach (var (profile, clone) in snapshot)
            {
                profile.EncryptedSecret = clone.EncryptedSecret;
                profile.EncryptedSessionToken = clone.EncryptedSessionToken;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Removes the stored secrets of a profile that is no longer saved. Call only after the save
    /// that dropped the profile succeeded; failures are ignored so the removal itself still stands.
    /// </summary>
    public async Task DeleteSecretsAsync(ConnectionProfile profile)
    {
        await _gate.WaitAsync();
        try
        {
            await TryDeleteSecretAsync(profile.EncryptedSecret);
            await TryDeleteSecretAsync(profile.EncryptedSessionToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<string> ProtectAsync(string value, string existing, List<string> created, CancellationToken cancellationToken)
    {
        var reference = await _secrets.ProtectAsync(value, existing, cancellationToken);
        if (reference.Length > 0 && !reference.Equals(existing, StringComparison.Ordinal)) created.Add(reference);
        return reference;
    }

    private async Task TryDeleteSecretAsync(string reference)
    {
        if (string.IsNullOrEmpty(reference)) return;
        try
        {
            await _secrets.DeleteAsync(reference);
        }
        catch (CryptographicException)
        {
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
