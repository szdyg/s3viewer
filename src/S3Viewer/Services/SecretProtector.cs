using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace S3Viewer.Services;

public interface ISecretProtector
{
    ValueTask<string> ProtectAsync(string value, string? existingValue = null, CancellationToken cancellationToken = default);
    ValueTask<string> UnprotectAsync(string value, CancellationToken cancellationToken = default);
    ValueTask DeleteAsync(string value, CancellationToken cancellationToken = default);
}

public static class SecretProtector
{
    public static ISecretProtector Create()
    {
        if (OperatingSystem.IsWindows()) return new WindowsSecretProtector();
        if (OperatingSystem.IsMacOS()) return new KeychainSecretProtector(new NativeCommandRunner());
        if (OperatingSystem.IsLinux()) return new SecretServiceSecretProtector(new NativeCommandRunner());
        throw new PlatformNotSupportedException("Secure credential storage requires Windows, macOS, or Linux.");
    }
}

[SupportedOSPlatform("windows")]
internal sealed class WindowsSecretProtector : ISecretProtector
{
    private static readonly byte[] Entropy = "S3Viewer.Profile.v1"u8.ToArray();

    public ValueTask<string> ProtectAsync(string value, string? existingValue = null, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(string.IsNullOrEmpty(value)
            ? ""
            : Convert.ToBase64String(ProtectedData.Protect(
                Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser)));

    public ValueTask<string> UnprotectAsync(string value, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Encoding.UTF8.GetString(ProtectedData.Unprotect(
            Convert.FromBase64String(value), Entropy, DataProtectionScope.CurrentUser)));

    public ValueTask DeleteAsync(string value, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}

internal abstract class NativeSecretProtector(string prefix) : ISecretProtector
{
    private readonly string _prefix = prefix;

    public async ValueTask<string> ProtectAsync(
        string value, string? existingValue = null, CancellationToken cancellationToken = default)
    {
        if (value.Length == 0)
        {
            if (!string.IsNullOrEmpty(existingValue)) await DeleteAsync(existingValue, cancellationToken);
            return "";
        }

        var token = IsToken(existingValue) ? existingValue! : _prefix + Guid.NewGuid().ToString("N");
        await StoreAsync(Account(token), Convert.ToBase64String(Encoding.UTF8.GetBytes(value)), cancellationToken);
        return token;
    }

    public async ValueTask<string> UnprotectAsync(string value, CancellationToken cancellationToken = default)
    {
        var encoded = await LookupAsync(Account(value), cancellationToken);
        return Encoding.UTF8.GetString(Convert.FromBase64String(encoded.Trim()));
    }

    public async ValueTask DeleteAsync(string value, CancellationToken cancellationToken = default)
    {
        if (!IsToken(value)) return;
        await DeleteEntryAsync(Account(value), cancellationToken);
    }

    protected abstract ValueTask StoreAsync(string account, string value, CancellationToken cancellationToken);
    protected abstract ValueTask<string> LookupAsync(string account, CancellationToken cancellationToken);
    protected abstract ValueTask DeleteEntryAsync(string account, CancellationToken cancellationToken);

    private bool IsToken(string? value) => value is not null &&
        value.StartsWith(_prefix, StringComparison.Ordinal) &&
        Guid.TryParseExact(value.AsSpan(_prefix.Length), "N", out _);

    private string Account(string value) => IsToken(value)
        ? value[_prefix.Length..]
        : throw new FormatException("The protected secret belongs to a different platform or format.");
}

internal sealed class KeychainSecretProtector(INativeCommandRunner runner) : NativeSecretProtector("keychain:v1:")
{
    protected override async ValueTask StoreAsync(string account, string value, CancellationToken cancellationToken) =>
        await runner.RunAsync("security", ["-q", "-i"],
            $"add-generic-password -a {account} -s S3Viewer -w {value} -U\n", cancellationToken: cancellationToken);

    protected override async ValueTask<string> LookupAsync(string account, CancellationToken cancellationToken) =>
        await runner.RunAsync("security",
            ["find-generic-password", "-a", account, "-s", "S3Viewer", "-w"], cancellationToken: cancellationToken);

    protected override async ValueTask DeleteEntryAsync(string account, CancellationToken cancellationToken) =>
        await runner.RunAsync("security", ["delete-generic-password", "-a", account, "-s", "S3Viewer"],
            ignoreExitCode: true, cancellationToken: cancellationToken);
}

internal sealed class SecretServiceSecretProtector(INativeCommandRunner runner) : NativeSecretProtector("secret-service:v1:")
{
    protected override async ValueTask StoreAsync(string account, string value, CancellationToken cancellationToken) =>
        await runner.RunAsync("secret-tool", ["store", "--label=S3Viewer", .. Attributes(account)], value,
            cancellationToken: cancellationToken);

    protected override async ValueTask<string> LookupAsync(string account, CancellationToken cancellationToken) =>
        await runner.RunAsync("secret-tool", ["lookup", .. Attributes(account)], cancellationToken: cancellationToken);

    protected override async ValueTask DeleteEntryAsync(string account, CancellationToken cancellationToken) =>
        await runner.RunAsync("secret-tool", ["clear", .. Attributes(account)],
            ignoreExitCode: true, cancellationToken: cancellationToken);

    private static string[] Attributes(string account) => ["service", "S3Viewer", "account", account];
}

internal interface INativeCommandRunner
{
    Task<string> RunAsync(
        string fileName, IReadOnlyList<string> arguments, string? input = null,
        bool ignoreExitCode = false, CancellationToken cancellationToken = default);
}

internal sealed class NativeCommandRunner : INativeCommandRunner
{
    public async Task<string> RunAsync(
        string fileName, IReadOnlyList<string> arguments, string? input = null,
        bool ignoreExitCode = false, CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start()) throw new CryptographicException($"Could not start {fileName}.");
            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            if (input is not null) await process.StandardInput.WriteAsync(input.AsMemory(), cancellationToken);
            process.StandardInput.Close();
            await process.WaitForExitAsync(cancellationToken);
            var error = await errorTask;
            if (!ignoreExitCode && process.ExitCode != 0)
                throw new CryptographicException($"{fileName} failed with exit code {process.ExitCode}: {error.Trim()}");
            return await outputTask;
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(true);
            throw;
        }
        catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            throw new CryptographicException($"Could not access secure storage with {fileName}.", error);
        }
    }
}
