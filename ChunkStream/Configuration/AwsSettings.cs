namespace ChunkStream.Configuration;

public class AwsSettings
{
    public const string SectionName = "AWS";
    public string Region { get; set; } = "us-east-1";
    public string BucketName { get; set; } = string.Empty;
    public string DynamoDbTableName { get; set; } = "VideoMetadata";
    public int PartSizeMb { get; set; } = 100;
    public int PresignedUrlExpirationMinutes { get; set; } = 60;
}
