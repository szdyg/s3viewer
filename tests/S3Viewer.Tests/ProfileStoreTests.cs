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
}
