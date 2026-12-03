using System.Text;
using S3Viewer.Services;
using Xunit;

namespace S3Viewer.Tests;

public sealed class SecretProtectorTests
{
    [Fact]
    public async Task KeychainStoresReferencesAndSendsSecretsOnlyThroughStandardInput()
    {
        var runner = new RecordingCommandRunner();
        var protector = new KeychainSecretProtector(runner);
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes("secret"));

        var token = await protector.ProtectAsync("secret");

        Assert.StartsWith("keychain:v1:", token, StringComparison.Ordinal);
        var store = Assert.Single(runner.Calls);
        var account = token["keychain:v1:".Length..];
        Assert.Equal("security", store.FileName);
        Assert.Equal(new[] { "-q", "-i" }, store.Arguments);
        Assert.Equal($"add-generic-password -a {account} -s S3Viewer -w {encoded} -U\n", store.Input);
        Assert.All(store.Arguments, argument => Assert.DoesNotContain("secret", argument, StringComparison.Ordinal));

        runner.NextOutput = encoded;
        Assert.Equal("secret", await protector.UnprotectAsync(token));
        Assert.Equal("", await protector.ProtectAsync("", token));
        var delete = runner.Calls[^1];
        Assert.Equal("delete-generic-password", delete.Arguments[0]);
        Assert.True(delete.IgnoreExitCode);
    }

    [Fact]
    public async Task SecretServiceUsesStandardInputAndReusesStoredReferences()
    {
        var runner = new RecordingCommandRunner();
        var protector = new SecretServiceSecretProtector(runner);
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes("secret"));

        var token = await protector.ProtectAsync("secret");
        var updatedToken = await protector.ProtectAsync("replacement", token);

        Assert.Equal(token, updatedToken);
        Assert.StartsWith("secret-service:v1:", token, StringComparison.Ordinal);
        Assert.All(runner.Calls, call => Assert.All(call.Arguments,
            argument => Assert.DoesNotContain("secret", argument, StringComparison.Ordinal)));
        Assert.Equal("store", runner.Calls[0].Arguments[0]);
        Assert.Equal(encoded, runner.Calls[0].Input);

        runner.NextOutput = encoded;
        Assert.Equal("secret", await protector.UnprotectAsync(token));
        Assert.Equal("lookup", runner.Calls[^1].Arguments[0]);
    }

    [Fact]
    public async Task WindowsProtectorKeepsDpapiRoundTripCompatibility()
    {
        if (!OperatingSystem.IsWindows()) return;
        var protector = new WindowsSecretProtector();

        var protectedValue = await protector.ProtectAsync("secret");

        Assert.NotEqual("secret", protectedValue);
        Assert.Equal("secret", await protector.UnprotectAsync(protectedValue));
    }
}

internal sealed record NativeCommandCall(
    string FileName, IReadOnlyList<string> Arguments, string? Input, bool IgnoreExitCode);

internal sealed class RecordingCommandRunner : INativeCommandRunner
{
    public List<NativeCommandCall> Calls { get; } = [];
    public string NextOutput { get; set; } = "";

    public Task<string> RunAsync(
        string fileName, IReadOnlyList<string> arguments, string? input = null,
        bool ignoreExitCode = false, CancellationToken cancellationToken = default)
    {
        Calls.Add(new NativeCommandCall(fileName, arguments.ToArray(), input, ignoreExitCode));
        return Task.FromResult(NextOutput);
    }
}
