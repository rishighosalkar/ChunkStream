using Amazon.S3;
using Amazon.S3.Model;
using ChunkStream.Configuration;
using ChunkStream.Models;
using Microsoft.Extensions.Options;

namespace ChunkStream.Services;

public interface IS3UploadService
{
    Task<(string UploadId, string S3Key)> InitiateMultipartUploadAsync(string videoId, string fileName, string contentType);
    Task<List<PresignedUrlResponse>> GeneratePresignedUrlsAsync(string s3Key, string uploadId, int startPart, int endPart);
    Task<string> CompleteMultipartUploadAsync(string s3Key, string uploadId, List<CompletedPartInfo> parts);
    Task AbortMultipartUploadAsync(string s3Key, string uploadId);
}

public class S3UploadService : IS3UploadService
{
    private readonly IAmazonS3 _s3Client;
    private readonly AwsSettings _settings;
    private readonly ILogger<S3UploadService> _logger;

    public S3UploadService(IAmazonS3 s3Client, IOptions<AwsSettings> settings, ILogger<S3UploadService> logger)
    {
        _s3Client = s3Client;
        _settings = settings.Value;
        _logger = logger;
    }

    public async Task<(string UploadId, string S3Key)> InitiateMultipartUploadAsync(string videoId, string fileName, string contentType)
    {
        var s3Key = $"videos/{videoId}/{fileName}";

        var request = new InitiateMultipartUploadRequest
        {
            BucketName = _settings.BucketName,
            Key = s3Key,
            ContentType = contentType,
            Metadata =
            {
                ["video-id"] = videoId
            }
        };

        var response = await _s3Client.InitiateMultipartUploadAsync(request);
        _logger.LogInformation("Initiated multipart upload {UploadId} for video {VideoId}", response.UploadId, videoId);

        return (response.UploadId, s3Key);
    }

    public Task<List<PresignedUrlResponse>> GeneratePresignedUrlsAsync(string s3Key, string uploadId, int startPart, int endPart)
    {
        var urls = new List<PresignedUrlResponse>();

        for (int partNumber = startPart; partNumber <= endPart; partNumber++)
        {
            var request = new GetPreSignedUrlRequest
            {
                BucketName = _settings.BucketName,
                Key = s3Key,
                Verb = HttpVerb.PUT,
                UploadId = uploadId,
                PartNumber = partNumber,
                Expires = DateTime.UtcNow.AddMinutes(_settings.PresignedUrlExpirationMinutes),
                ContentType = "application/octet-stream"
            };

            var url = _s3Client.GetPreSignedURL(request);
            urls.Add(new PresignedUrlResponse(partNumber, url));
        }

        _logger.LogInformation("Generated {Count} presigned URLs for key {S3Key}, parts {Start}-{End}",
            urls.Count, s3Key, startPart, endPart);

        return Task.FromResult(urls);
    }

    public async Task<string> CompleteMultipartUploadAsync(string s3Key, string uploadId, List<CompletedPartInfo> parts)
    {
        var request = new CompleteMultipartUploadRequest
        {
            BucketName = _settings.BucketName,
            Key = s3Key,
            UploadId = uploadId,
            PartETags = parts
                .OrderBy(p => p.PartNumber)
                .Select(p => new PartETag(p.PartNumber, p.ETag))
                .ToList()
        };

        var response = await _s3Client.CompleteMultipartUploadAsync(request);
        _logger.LogInformation("Completed multipart upload for {S3Key}, location: {Location}", s3Key, response.Location);

        return response.Location;
    }

    public async Task AbortMultipartUploadAsync(string s3Key, string uploadId)
    {
        await _s3Client.AbortMultipartUploadAsync(new AbortMultipartUploadRequest
        {
            BucketName = _settings.BucketName,
            Key = s3Key,
            UploadId = uploadId
        });

        _logger.LogInformation("Aborted multipart upload {UploadId} for {S3Key}", uploadId, s3Key);
    }
}
