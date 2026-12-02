namespace S3Viewer.Services;

public static class S3Error
{
    public static string Describe(Exception exception)
    {
        if (exception is Amazon.S3.AmazonS3Exception s3)
            return $"{s3.ErrorCode ?? s3.StatusCode.ToString()}: {s3.Message}";
        if (exception is Amazon.Runtime.AmazonServiceException service)
            return $"{service.ErrorCode ?? service.StatusCode.ToString()}: {service.Message}";
        return exception.Message;
    }
}
