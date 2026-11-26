using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Util;

namespace MediaPlatform.Media.Api.Services;

public interface IFileStorageService
{
    /// <summary>Uploads a file to the public bucket and returns a browser-accessible URL.</summary>
    Task<string> UploadFileAsync(Stream fileStream, string fileName, string contentType);

    /// <summary>Uploads an unprocessed file to the private staging bucket under <paramref name="key"/>.</summary>
    Task UploadRawAsync(Stream fileStream, string key, string contentType, CancellationToken cancellationToken = default);

    /// <summary>Downloads an object from the private staging bucket to a local file.</summary>
    Task DownloadRawToFileAsync(string key, string destinationPath, CancellationToken cancellationToken = default);

    /// <summary>Deletes an object from the private staging bucket.</summary>
    Task DeleteRawAsync(string key, CancellationToken cancellationToken = default);
}

public class MinioStorageService : IFileStorageService
{
    private const string PublicBucket = "media-platform";
    private const string RawBucket = "media-uploads";

    private readonly IAmazonS3 _s3Client;
    private readonly string _endpoint;
    private readonly string _publicEndpoint;

    public MinioStorageService(IConfiguration configuration)
    {
        _endpoint = configuration["Minio:Endpoint"] ?? "http://localhost:9000";
        _publicEndpoint = configuration["Minio:PublicEndpoint"] ?? _endpoint;
        var config = new AmazonS3Config
        {
            ServiceURL = _endpoint,
            ForcePathStyle = true
        };

        _s3Client = new AmazonS3Client("miniouser", "miniopassword", config);
    }

    public async Task<string> UploadFileAsync(Stream fileStream, string fileName, string contentType)
    {
        await EnsureBucketAsync(PublicBucket, isPublic: true);

        var uniqueFileName = $"{Guid.NewGuid()}_{Path.GetFileName(fileName)}";

        await _s3Client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = PublicBucket,
            Key = uniqueFileName,
            InputStream = fileStream,
            ContentType = contentType
        });

        return $"{_publicEndpoint}/{PublicBucket}/{uniqueFileName}";
    }

    public async Task UploadRawAsync(Stream fileStream, string key, string contentType, CancellationToken cancellationToken = default)
    {
        await EnsureBucketAsync(RawBucket, isPublic: false, cancellationToken);

        await _s3Client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = RawBucket,
            Key = key,
            InputStream = fileStream,
            ContentType = contentType
        }, cancellationToken);
    }

    public async Task DownloadRawToFileAsync(string key, string destinationPath, CancellationToken cancellationToken = default)
    {
        using var response = await _s3Client.GetObjectAsync(RawBucket, key, cancellationToken);
        await response.WriteResponseStreamToFileAsync(destinationPath, append: false, cancellationToken);
    }

    public Task DeleteRawAsync(string key, CancellationToken cancellationToken = default) =>
        _s3Client.DeleteObjectAsync(RawBucket, key, cancellationToken);

    private async Task EnsureBucketAsync(string bucketName, bool isPublic, CancellationToken cancellationToken = default)
    {
        if (await AmazonS3Util.DoesS3BucketExistV2Async(_s3Client, bucketName)) return;

        await _s3Client.PutBucketAsync(new PutBucketRequest { BucketName = bucketName }, cancellationToken);

        if (!isPublic) return;

        var publicPolicy = $$"""
        {
            "Version": "2012-10-17",
            "Statement": [
                {
                    "Sid": "PublicRead",
                    "Effect": "Allow",
                    "Principal": "*",
                    "Action": ["s3:GetObject"],
                    "Resource": ["arn:aws:s3:::{{bucketName}}/*"]
                }
            ]
        }
        """;
        await _s3Client.PutBucketPolicyAsync(new PutBucketPolicyRequest
        {
            BucketName = bucketName,
            Policy = publicPolicy
        }, cancellationToken);
    }
}
