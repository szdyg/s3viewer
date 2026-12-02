using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using S3Viewer.Models;

namespace S3Viewer.Services;

public sealed class ProfileStore
{
    private static readonly byte[] Entropy = "S3Viewer.Profile.v1"u8.ToArray();
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly JsonSerializerOptions _json = new() { WriteIndented = true };

    public ProfileStore(string? path = null)
    {
        _path = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "S3Viewer", "connections.json");
    }

    public async Task<IReadOnlyList<ConnectionProfile>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(_path)) return [];
            await using var stream = File.OpenRead(_path);
            var profiles = await JsonSerializer.DeserializeAsync<List<ConnectionProfile>>(stream, _json, cancellationToken) ?? [];
            foreach (var profile in profiles)
            {
                if (!string.IsNullOrWhiteSpace(profile.EncryptedSecret))
                    profile.SecretAccessKey = Unprotect(profile.EncryptedSecret);
                if (!string.IsNullOrWhiteSpace(profile.EncryptedSessionToken))
                    profile.SessionToken = Unprotect(profile.EncryptedSessionToken);
            }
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
            var snapshot = profiles.Select(profile =>
            {
                var clone = profile.Clone();
                clone.EncryptedSecret = Protect(profile.SecretAccessKey);
                clone.EncryptedSessionToken = Protect(profile.SessionToken);
                return clone;
            }).ToList();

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

    private static string Protect(string value) => string.IsNullOrEmpty(value)
        ? ""
        : Convert.ToBase64String(ProtectedData.Protect(
            Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser));

    private static string Unprotect(string value) => Encoding.UTF8.GetString(ProtectedData.Unprotect(
        Convert.FromBase64String(value), Entropy, DataProtectionScope.CurrentUser));
}
