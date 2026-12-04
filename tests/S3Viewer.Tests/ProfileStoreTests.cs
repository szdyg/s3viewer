using Avalonia.Headless.XUnit;
using System.Text;
using System.Text.Json;
using S3Viewer.Models;
using S3Viewer.Services;
using Xunit;

namespace S3Viewer.Tests;

public sealed class ProfileStoreTests
{
    [Fact]
    public async Task SecretRoundTripsWithoutPlaintextOnDisk()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "connections.json");
        var store = new ProfileStore(path, new TestSecretProtector());
        var profile = new ConnectionProfile
        {
            Name = "Test",
            AccessKeyId = "access-id",
            SecretAccessKey = "a secret that must not appear in json",
            SessionToken = "a session token that must not appear in json"
        };
        await store.SaveAsync([profile]);
        var json = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain(profile.SecretAccessKey, json, StringComparison.Ordinal);
        Assert.DoesNotContain(profile.SessionToken, json, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(json);
        Assert.False(document.RootElement[0].TryGetProperty("SecretAccessKey", out _));
        Assert.False(document.RootElement[0].TryGetProperty("SessionToken", out _));

        var loaded = Assert.Single(await store.LoadAsync());
        Assert.Equal(profile.SecretAccessKey, loaded.SecretAccessKey);
        Assert.Equal(profile.SessionToken, loaded.SessionToken);
        Assert.Equal(profile.AccessKeyId, loaded.AccessKeyId);
    }

    [Fact]
    public async Task SaveReusesStoredReferencesAndDeletesClearedSecrets()
    {
        var protector = new TestSecretProtector();
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "connections.json");
        var store = new ProfileStore(path, protector);
        await store.SaveAsync([new ConnectionProfile
        {
            Name = "Test",
            SecretAccessKey = "first secret",
            SessionToken = "session token"
        }]);
        var loaded = Assert.Single(await store.LoadAsync());
        var secretReference = loaded.EncryptedSecret;
        var sessionReference = loaded.EncryptedSessionToken;
        loaded.SecretAccessKey = "replacement";
        loaded.SessionToken = "";

        await store.SaveAsync([loaded]);

        Assert.Contains(secretReference, protector.ExistingValues);
        Assert.Contains(sessionReference, protector.DeletedValues);
    }

    [Fact]
    public async Task UndecryptableProfileDoesNotBlockOthersAndKeepsStoredSecret()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "connections.json");
        var store = new ProfileStore(path, new TestSecretProtector());
        await store.SaveAsync([new ConnectionProfile { Name = "Good", AccessKeyId = "id", SecretAccessKey = "secret" }]);
        var profiles = JsonSerializer.Deserialize<List<ConnectionProfile>>(await File.ReadAllTextAsync(path))!;
        var foreignSecret = Convert.ToBase64String("not protected data"u8.ToArray());
        profiles.Add(new ConnectionProfile { Name = "Foreign", AccessKeyId = "id2", EncryptedSecret = foreignSecret });
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(profiles));

        var loaded = await store.LoadAsync();

        Assert.Equal("secret", loaded.Single(profile => profile.Name == "Good").SecretAccessKey);
        var foreign = loaded.Single(profile => profile.Name == "Foreign");
        Assert.True(foreign.CredentialsUnavailable);
        await store.SaveAsync(loaded);
        Assert.Contains(foreignSecret, await File.ReadAllTextAsync(path), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task UnreadableFileIsBackedUpBeforeItCanBeOverwritten()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "connections.json");
        await File.WriteAllTextAsync(path, "{ not json");
        var store = new ProfileStore(path, new TestSecretProtector());

        await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync());

        var backup = Assert.Single(Directory.GetFiles(directory, "connections.json.unreadable-*.bak"));
        Assert.Equal("{ not json", await File.ReadAllTextAsync(backup));
    }
    [Fact]
    public async Task SaveKeepsLiveProfilesOnTheirStoredReferences()
    {
        var protector = new TestSecretProtector();
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "connections.json");
        var store = new ProfileStore(path, protector);
        var profile = new ConnectionProfile { Name = "New", SecretAccessKey = "secret", SessionToken = "token" };

        await store.SaveAsync([profile]);
        var secretReference = profile.EncryptedSecret;
        var sessionReference = profile.EncryptedSessionToken;
        await store.SaveAsync([profile]);

        Assert.NotEqual("", secretReference);
        Assert.NotEqual("", sessionReference);
        Assert.Equal(secretReference, profile.EncryptedSecret);
        Assert.Contains(secretReference, protector.ExistingValues);
        Assert.Contains(sessionReference, protector.ExistingValues);
    }

    [Fact]
    public async Task DeletingSecretsRemovesBothStoredReferences()
    {
        var protector = new TestSecretProtector();
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "connections.json");
        var store = new ProfileStore(path, protector);
        var profile = new ConnectionProfile { Name = "Gone", SecretAccessKey = "secret", SessionToken = "token" };
        await store.SaveAsync([profile]);

        await store.SaveAsync([]);
        await store.DeleteSecretsAsync(profile);

        Assert.Contains(profile.EncryptedSecret, protector.DeletedValues);
        Assert.Contains(profile.EncryptedSessionToken, protector.DeletedValues);
    }

    [Fact]
    public async Task FailedSaveRemovesSecretsItJustStoredAndKeepsLiveReferences()
    {
        var protector = new TestSecretProtector();
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "connections.json");
        Directory.CreateDirectory(path); // A directory in place of the file makes the final move fail.
        var store = new ProfileStore(path, protector);
        var profile = new ConnectionProfile { Name = "New", SecretAccessKey = "secret" };

        await Assert.ThrowsAnyAsync<Exception>(() => store.SaveAsync([profile]));

        Assert.Equal("", profile.EncryptedSecret);
        Assert.Single(protector.DeletedValues);
    }
}

internal sealed class TestSecretProtector : ISecretProtector
{
    private const string Prefix = "test:";
    public List<string> ExistingValues { get; } = [];
    public List<string> DeletedValues { get; } = [];

    public ValueTask<string> ProtectAsync(
        string value, string? existingValue = null, CancellationToken cancellationToken = default)
    {
        if (value.Length == 0)
        {
            if (!string.IsNullOrEmpty(existingValue)) DeletedValues.Add(existingValue);
            return ValueTask.FromResult("");
        }
        if (!string.IsNullOrEmpty(existingValue)) ExistingValues.Add(existingValue);
        return ValueTask.FromResult(existingValue?.StartsWith(Prefix, StringComparison.Ordinal) == true
            ? existingValue
            : Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(value)));
    }

    public ValueTask<string> UnprotectAsync(string value, CancellationToken cancellationToken = default) =>
        value.StartsWith(Prefix, StringComparison.Ordinal)
            ? ValueTask.FromResult(Encoding.UTF8.GetString(Convert.FromBase64String(value[Prefix.Length..])))
            : throw new FormatException("Unknown protected value.");

    public ValueTask DeleteAsync(string value, CancellationToken cancellationToken = default)
    {
        DeletedValues.Add(value);
        return ValueTask.CompletedTask;
    }
}
