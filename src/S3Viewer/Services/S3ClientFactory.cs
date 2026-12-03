using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using S3Viewer.Models;

namespace S3Viewer.Services;

public interface IS3ClientFactory
{
    IAmazonS3 Create(ConnectionProfile profile);
}

public sealed class S3ClientFactory : IS3ClientFactory
{
    public IAmazonS3 Create(ConnectionProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.AccessKeyId)) throw new ArgumentException(Localization.Get("Validation.AccessKeyRequired"), nameof(profile));
        if (string.IsNullOrWhiteSpace(profile.SecretAccessKey)) throw new ArgumentException(Localization.Get("Validation.SecretKeyRequired"), nameof(profile));
        if (string.IsNullOrWhiteSpace(profile.Region)) throw new ArgumentException(Localization.Get("Validation.RegionRequired"), nameof(profile));

        AWSCredentials credentials = string.IsNullOrWhiteSpace(profile.SessionToken)
            ? new BasicAWSCredentials(profile.AccessKeyId, profile.SecretAccessKey)
            : new SessionAWSCredentials(profile.AccessKeyId, profile.SecretAccessKey, profile.SessionToken);

        var config = new AmazonS3Config
        {
            RegionEndpoint = RegionEndpoint.GetBySystemName(profile.Region),
            ForcePathStyle = profile.UsePathStyle,
            UseHttp = profile.UseHttp,
            UseDualstackEndpoint = profile.UseDualStack,
            UseAccelerateEndpoint = profile.UseAcceleration,
            MaxErrorRetry = profile.MaxRetries,
            Timeout = TimeSpan.FromSeconds(100),
            SignatureVersion = profile.SignatureVersion
        };
        if (profile.IsCustomEndpoint)
        {
            // Setting ServiceURL clears RegionEndpoint, after which the SDK infers the signing
            // region from the host (usually us-east-1). Keep signing with the configured region.
            config.ServiceURL = profile.Endpoint.Trim();
            config.AuthenticationRegion = profile.Region.Trim();
        }
        return new AmazonS3Client(credentials, config);
    }
}
