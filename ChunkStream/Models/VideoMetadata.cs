namespace ChunkStream.Models;

public class VideoMetadata
{
    public string VideoId { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public string ContentType { get; set; } = "video/mp4";
    public string Status { get; set; } = VideoStatus.Initiated;
    public string? S3Key { get; set; }
    public string? S3Url { get; set; }
    public string? UploadId { get; set; }
    public int TotalParts { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public static class VideoStatus
{
    public const string Initiated = "Initiated";
    public const string Uploading = "Uploading";
    public const string Completing = "Completing";
    public const string Completed = "Completed";
    public const string Failed = "Failed";
}

public record InitiateUploadRequest(string FileName, long FileSizeBytes, string? ContentType);

public record InitiateUploadResponse(
    string VideoId,
    string UploadId,
    string S3Key,
    int TotalParts,
    long PartSizeBytes);

public record GetPresignedUrlsRequest(int StartPart, int EndPart);

public record PresignedUrlResponse(int PartNumber, string Url);

public record CompleteUploadRequest(List<CompletedPartInfo> Parts);

public record CompletedPartInfo(int PartNumber, string ETag);

public record AbortUploadRequest(string Reason);

public record VideoStatusResponse(
    string VideoId,
    string FileName,
    string Status,
    string? S3Url,
    DateTime CreatedAt,
    DateTime UpdatedAt);
