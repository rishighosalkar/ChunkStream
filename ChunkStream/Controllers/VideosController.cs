using ChunkStream.Configuration;
using ChunkStream.Models;
using ChunkStream.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace ChunkStream.Controllers;

[ApiController]
[Route("api/[controller]")]
public class VideosController : ControllerBase
{
    private readonly IS3UploadService _s3Service;
    private readonly IVideoMetadataService _metadataService;
    private readonly AwsSettings _settings;
    private readonly ILogger<VideosController> _logger;

    public VideosController(
        IS3UploadService s3Service,
        IVideoMetadataService metadataService,
        IOptions<AwsSettings> settings,
        ILogger<VideosController> logger)
    {
        _s3Service = s3Service;
        _metadataService = metadataService;
        _settings = settings.Value;
        _logger = logger;
    }

    /// <summary>
    /// Step 1: Initiate a multipart upload. Returns uploadId, videoId, and part info.
    /// </summary>
    [HttpPost("initiate")]
    public async Task<ActionResult<InitiateUploadResponse>> InitiateUpload([FromBody] InitiateUploadRequest request)
    {
        if (request.FileSizeBytes <= 0)
            return BadRequest("FileSizeBytes must be greater than 0.");

        if (string.IsNullOrWhiteSpace(request.FileName))
            return BadRequest("FileName is required.");

        var videoId = Guid.NewGuid().ToString();
        var contentType = request.ContentType ?? "video/mp4";
        var partSizeBytes = (long)_settings.PartSizeMb * 1024 * 1024;
        var totalParts = (int)Math.Ceiling((double)request.FileSizeBytes / partSizeBytes);

        var (uploadId, s3Key) = await _s3Service.InitiateMultipartUploadAsync(videoId, request.FileName, contentType);

        var metadata = new VideoMetadata
        {
            VideoId = videoId,
            FileName = request.FileName,
            FileSizeBytes = request.FileSizeBytes,
            ContentType = contentType,
            Status = VideoStatus.Initiated,
            S3Key = s3Key,
            UploadId = uploadId,
            TotalParts = totalParts,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        await _metadataService.CreateAsync(metadata);

        _logger.LogInformation("Upload initiated: VideoId={VideoId}, Parts={TotalParts}, PartSize={PartSizeMb}MB",
            videoId, totalParts, _settings.PartSizeMb);

        return Ok(new InitiateUploadResponse(videoId, uploadId, s3Key, totalParts, partSizeBytes));
    }

    /// <summary>
    /// Step 2: Get presigned URLs for a range of parts. Client uploads directly to S3 using these URLs.
    /// </summary>
    [HttpPost("{videoId}/presigned-urls")]
    public async Task<ActionResult<List<PresignedUrlResponse>>> GetPresignedUrls(
        string videoId,
        [FromBody] GetPresignedUrlsRequest request)
    {
        var metadata = await _metadataService.GetAsync(videoId);
        if (metadata == null)
            return NotFound($"Video {videoId} not found.");

        if (request.StartPart < 1 || request.EndPart > metadata.TotalParts || request.StartPart > request.EndPart)
            return BadRequest($"Invalid part range. Valid range: 1-{metadata.TotalParts}.");

        // Cap batch size to avoid generating too many URLs at once
        const int maxBatchSize = 100;
        if (request.EndPart - request.StartPart + 1 > maxBatchSize)
            return BadRequest($"Max {maxBatchSize} presigned URLs per request.");

        var urls = await _s3Service.GeneratePresignedUrlsAsync(
            metadata.S3Key!, metadata.UploadId!, request.StartPart, request.EndPart);

        if (metadata.Status == VideoStatus.Initiated)
            await _metadataService.UpdateStatusAsync(videoId, VideoStatus.Uploading);

        return Ok(urls);
    }

    /// <summary>
    /// Step 3: Complete the multipart upload after all parts are uploaded.
    /// </summary>
    [HttpPost("{videoId}/complete")]
    public async Task<ActionResult<VideoStatusResponse>> CompleteUpload(
        string videoId,
        [FromBody] CompleteUploadRequest request)
    {
        var metadata = await _metadataService.GetAsync(videoId);
        if (metadata == null)
            return NotFound($"Video {videoId} not found.");

        if (request.Parts == null || request.Parts.Count == 0)
            return BadRequest("Parts list is required.");

        await _metadataService.UpdateStatusAsync(videoId, VideoStatus.Completing);

        try
        {
            var location = await _s3Service.CompleteMultipartUploadAsync(
                metadata.S3Key!, metadata.UploadId!, request.Parts);

            // S3 notification Lambda will set final status to Completed,
            // but we also set it here as a fallback
            await _metadataService.UpdateStatusAsync(videoId, VideoStatus.Completed, location);

            var updated = await _metadataService.GetAsync(videoId);
            return Ok(new VideoStatusResponse(
                updated!.VideoId, updated.FileName, updated.Status, updated.S3Url,
                updated.CreatedAt, updated.UpdatedAt));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to complete upload for video {VideoId}", videoId);
            await _metadataService.UpdateStatusAsync(videoId, VideoStatus.Failed);
            return StatusCode(500, "Failed to complete multipart upload.");
        }
    }

    /// <summary>
    /// Abort an in-progress multipart upload.
    /// </summary>
    [HttpPost("{videoId}/abort")]
    public async Task<IActionResult> AbortUpload(string videoId)
    {
        var metadata = await _metadataService.GetAsync(videoId);
        if (metadata == null)
            return NotFound($"Video {videoId} not found.");

        await _s3Service.AbortMultipartUploadAsync(metadata.S3Key!, metadata.UploadId!);
        await _metadataService.UpdateStatusAsync(videoId, VideoStatus.Failed);

        return Ok(new { Message = "Upload aborted.", VideoId = videoId });
    }

    /// <summary>
    /// Get video upload status.
    /// </summary>
    [HttpGet("{videoId}")]
    public async Task<ActionResult<VideoStatusResponse>> GetStatus(string videoId)
    {
        var metadata = await _metadataService.GetAsync(videoId);
        if (metadata == null)
            return NotFound($"Video {videoId} not found.");

        return Ok(new VideoStatusResponse(
            metadata.VideoId, metadata.FileName, metadata.Status, metadata.S3Url,
            metadata.CreatedAt, metadata.UpdatedAt));
    }
}
