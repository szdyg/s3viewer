using Avalonia.Headless.XUnit;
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
        var store = new ProfileStore(path);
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
    public async Task UndecryptableProfileDoesNotBlockOthersAndKeepsStoredSecret()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "connections.json");
        var store = new ProfileStore(path);
        await store.SaveAsync([new ConnectionProfile { Name = "Good", AccessKeyId = "id", SecretAccessKey = "secret" }]);
        var profiles = JsonSerializer.Deserialize<List<ConnectionProfile>>(await File.ReadAllTextAsync(path))!;
        var foreignSecret = Convert.ToBase64String("not dpapi data"u8.ToArray());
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
        var store = new ProfileStore(path);

        await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync());

        var backup = Assert.Single(Directory.GetFiles(directory, "connections.json.unreadable-*.bak"));
        Assert.Equal("{ not json", await File.ReadAllTextAsync(backup));
    }
}
