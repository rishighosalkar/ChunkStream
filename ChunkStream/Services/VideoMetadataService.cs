using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using ChunkStream.Configuration;
using ChunkStream.Models;
using Microsoft.Extensions.Options;

namespace ChunkStream.Services;

public interface IVideoMetadataService
{
    Task CreateAsync(VideoMetadata metadata);
    Task<VideoMetadata?> GetAsync(string videoId);
    Task UpdateStatusAsync(string videoId, string status, string? s3Url = null);
}

public class VideoMetadataService : IVideoMetadataService
{
    private readonly IAmazonDynamoDB _dynamoDb;
    private readonly string _tableName;
    private readonly ILogger<VideoMetadataService> _logger;

    public VideoMetadataService(IAmazonDynamoDB dynamoDb, IOptions<AwsSettings> settings, ILogger<VideoMetadataService> logger)
    {
        _dynamoDb = dynamoDb;
        _tableName = settings.Value.DynamoDbTableName;
        _logger = logger;
    }

    public async Task CreateAsync(VideoMetadata metadata)
    {
        var item = new Dictionary<string, AttributeValue>
        {
            ["VideoId"] = new() { S = metadata.VideoId },
            ["FileName"] = new() { S = metadata.FileName },
            ["FileSizeBytes"] = new() { N = metadata.FileSizeBytes.ToString() },
            ["ContentType"] = new() { S = metadata.ContentType },
            ["Status"] = new() { S = metadata.Status },
            ["S3Key"] = new() { S = metadata.S3Key ?? "" },
            ["UploadId"] = new() { S = metadata.UploadId ?? "" },
            ["TotalParts"] = new() { N = metadata.TotalParts.ToString() },
            ["CreatedAt"] = new() { S = metadata.CreatedAt.ToString("O") },
            ["UpdatedAt"] = new() { S = metadata.UpdatedAt.ToString("O") }
        };

        await _dynamoDb.PutItemAsync(new PutItemRequest { TableName = _tableName, Item = item });
        _logger.LogInformation("Created video metadata for {VideoId}", metadata.VideoId);
    }

    public async Task<VideoMetadata?> GetAsync(string videoId)
    {
        var response = await _dynamoDb.GetItemAsync(new GetItemRequest
        {
            TableName = _tableName,
            Key = new Dictionary<string, AttributeValue>
            {
                ["VideoId"] = new() { S = videoId }
            }
        });

        if (!response.IsItemSet) return null;

        var item = response.Item;
        return new VideoMetadata
        {
            VideoId = item["VideoId"].S,
            FileName = item["FileName"].S,
            FileSizeBytes = long.Parse(item["FileSizeBytes"].N),
            ContentType = item["ContentType"].S,
            Status = item["Status"].S,
            S3Key = item.GetValueOrDefault("S3Key")?.S,
            S3Url = item.GetValueOrDefault("S3Url")?.S,
            UploadId = item.GetValueOrDefault("UploadId")?.S,
            TotalParts = int.Parse(item["TotalParts"].N),
            CreatedAt = DateTime.Parse(item["CreatedAt"].S),
            UpdatedAt = DateTime.Parse(item["UpdatedAt"].S)
        };
    }

    public async Task UpdateStatusAsync(string videoId, string status, string? s3Url = null)
    {
        var updateExpr = "SET #status = :status, UpdatedAt = :updatedAt";
        var exprValues = new Dictionary<string, AttributeValue>
        {
            [":status"] = new() { S = status },
            [":updatedAt"] = new() { S = DateTime.UtcNow.ToString("O") }
        };
        var exprNames = new Dictionary<string, string>
        {
            ["#status"] = "Status"
        };

        if (s3Url != null)
        {
            updateExpr += ", S3Url = :s3Url";
            exprValues[":s3Url"] = new() { S = s3Url };
        }

        await _dynamoDb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = _tableName,
            Key = new Dictionary<string, AttributeValue>
            {
                ["VideoId"] = new() { S = videoId }
            },
            UpdateExpression = updateExpr,
            ExpressionAttributeValues = exprValues,
            ExpressionAttributeNames = exprNames
        });

        _logger.LogInformation("Updated video {VideoId} status to {Status}", videoId, status);
    }
}
