using System.Text.Json.Serialization;

namespace S3Viewer.Models;

public sealed class ConnectionProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "New connection";
    public string Region { get; set; } = "";
    public string Endpoint { get; set; } = "";
    public string AccessKeyId { get; set; } = "";
    [JsonIgnore]
    public string SessionToken { get; set; } = "";
    public bool UsePathStyle { get; set; } = true;
    public bool UseHttp { get; set; }
    public bool UseDualStack { get; set; }
    public bool UseAcceleration { get; set; }
    public string SignatureVersion { get; set; } = "4";
    public int MaxRetries { get; set; } = 3;
    public string EncryptedSecret { get; set; } = "";
    public string EncryptedSessionToken { get; set; } = "";

    [JsonIgnore]
    public string SecretAccessKey { get; set; } = "";

    [JsonIgnore]
    public bool IsCustomEndpoint => !string.IsNullOrWhiteSpace(Endpoint);

    /// <summary>
    /// Set when the stored secret could not be decrypted (for example, the file came from another
    /// operating system account). The protected values are kept on save until the user re-enters them.
    /// </summary>
    [JsonIgnore]
    public bool CredentialsUnavailable { get; set; }

    public ConnectionProfile Clone() => (ConnectionProfile)MemberwiseClone();
}
