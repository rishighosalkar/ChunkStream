// This is a standalone Lambda function project.
// Deploy separately as an AWS Lambda function triggered by S3 ObjectCreated events.
//
// Required NuGet packages for the Lambda project:
//   Amazon.Lambda.Core
//   Amazon.Lambda.S3Events
//   Amazon.Lambda.Serialization.SystemTextJson
//   AWSSDK.DynamoDBv2
//
// Environment variables:
//   DYNAMODB_TABLE_NAME - Name of the DynamoDB table (default: VideoMetadata)
//   AWS_REGION - AWS region

using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Lambda.Core;
using Amazon.Lambda.S3Events;
using System.Web;

[assembly: LambdaSerializer(typeof(Amazon.Lambda.Serialization.SystemTextJson.DefaultLambdaJsonSerializer))]

namespace ChunkStream.Lambda;

public class S3NotificationHandler
{
    private readonly IAmazonDynamoDB _dynamoDb;
    private readonly string _tableName;

    public S3NotificationHandler()
    {
        _dynamoDb = new AmazonDynamoDBClient();
        _tableName = Environment.GetEnvironmentVariable("DYNAMODB_TABLE_NAME") ?? "VideoMetadata";
    }

    // Constructor for testing
    public S3NotificationHandler(IAmazonDynamoDB dynamoDb, string tableName)
    {
        _dynamoDb = dynamoDb;
        _tableName = tableName;
    }

    public async Task FunctionHandler(S3Event s3Event, ILambdaContext context)
    {
        foreach (var record in s3Event.Records)
        {
            var bucket = record.S3.Bucket.Name;
            var key = HttpUtility.UrlDecode(record.S3.Object.Key);
            var eventName = record.EventName;

            context.Logger.LogInformation($"Processing S3 event: {eventName} for {bucket}/{key}");

            // Extract videoId from key pattern: videos/{videoId}/{fileName}
            var segments = key.Split('/');
            if (segments.Length < 3 || segments[0] != "videos")
            {
                context.Logger.LogWarning($"Skipping non-video key: {key}");
                continue;
            }

            var videoId = segments[1];
            var s3Url = $"https://{bucket}.s3.amazonaws.com/{key}";

            try
            {
                if (eventName.StartsWith("ObjectCreated"))
                {
                    await UpdateVideoStatus(videoId, "Completed", s3Url, key);
                    context.Logger.LogInformation($"Updated video {videoId} to Completed with URL {s3Url}");
                }
                else if (eventName.StartsWith("ObjectRemoved"))
                {
                    await UpdateVideoStatus(videoId, "Deleted", null, key);
                    context.Logger.LogInformation($"Updated video {videoId} to Deleted");
                }
            }
            catch (Exception ex)
            {
                context.Logger.LogError($"Error processing video {videoId}: {ex.Message}");
                throw; // Let Lambda retry
            }
        }
    }

    private async Task UpdateVideoStatus(string videoId, string status, string? s3Url, string s3Key)
    {
        var updateExpr = "SET #status = :status, UpdatedAt = :updatedAt, S3Key = :s3Key";
        var exprValues = new Dictionary<string, AttributeValue>
        {
            [":status"] = new() { S = status },
            [":updatedAt"] = new() { S = DateTime.UtcNow.ToString("O") },
            [":s3Key"] = new() { S = s3Key }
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
    }
}
