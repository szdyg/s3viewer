using System.Text.Json.Serialization;

namespace S3Viewer.Models;

public sealed class ConnectionProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "New connection";
    public string Provider { get; set; } = "Amazon S3";
    public string Region { get; set; } = "us-east-1";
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

    public ConnectionProfile Clone() => (ConnectionProfile)MemberwiseClone();
}
