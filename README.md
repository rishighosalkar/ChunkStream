# ChunkStream

A .NET 8 microservice for handling large video uploads (up to 100GB+) using S3 multipart uploads with presigned URLs and DynamoDB metadata tracking.

## Architecture

```
Client                          API                         AWS
  │                              │                           │
  ├─ POST /initiate ────────────►│── InitiateMultipartUpload─►│ S3
  │◄─ videoId, uploadId, parts ──│                           │
  │                              │                           │
  ├─ POST /presigned-urls ──────►│── GetPreSignedURL ────────►│ S3
  │◄─ presigned URLs ────────────│                           │
  │                              │                           │
  ├─ PUT (direct to S3) ────────────────────────────────────►│ S3
  │  (upload each part)                                      │
  │                              │                           │
  ├─ POST /complete ────────────►│── CompleteMultipartUpload─►│ S3
  │◄─ status ────────────────────│                           │
  │                              │                           │
  │                              │   S3 Event Notification──►│ Lambda
  │                              │                           │── Update DynamoDB
  │                              │                           │   (status=Completed, s3Url)
```

## API Endpoints

### 1. Initiate Upload
```
POST /api/videos/initiate
{
  "fileName": "my-video.mp4",
  "fileSizeBytes": 107374182400,
  "contentType": "video/mp4"
}
```
Response: `{ videoId, uploadId, s3Key, totalParts, partSizeBytes }`

### 2. Get Presigned URLs (batch, max 100 per request)
```
POST /api/videos/{videoId}/presigned-urls
{
  "startPart": 1,
  "endPart": 50
}
```
Response: `[{ partNumber, url }]`

### 3. Upload Parts (client → S3 directly)
```
PUT {presignedUrl}
Content-Type: application/octet-stream
Body: <binary part data>
```
Save the ETag from each response header.

### 4. Complete Upload
```
POST /api/videos/{videoId}/complete
{
  "parts": [
    { "partNumber": 1, "eTag": "\"abc123\"" },
    { "partNumber": 2, "eTag": "\"def456\"" }
  ]
}
```

### 5. Get Status
```
GET /api/videos/{videoId}
```

### 6. Abort Upload
```
POST /api/videos/{videoId}/abort
```

## Infrastructure Setup

Deploy the CloudFormation/SAM template:
```bash
sam deploy --template-file Infrastructure/template.yaml \
  --stack-name chunkstream \
  --parameter-overrides Environment=dev BucketName=my-video-uploads \
  --capabilities CAPABILITY_NAMED_IAM \
  --resolve-s3
```

This creates:
- S3 bucket with multipart upload lifecycle, encryption, versioning, CORS
- DynamoDB table (pay-per-request, encrypted, PITR enabled)
- Lambda function for S3 → DynamoDB notifications
- IAM roles with least-privilege policies

## Configuration

Set in `appsettings.json` or environment variables:
```json
{
  "AWS": {
    "Region": "us-east-1",
    "BucketName": "video-uploads-bucket-dev",
    "DynamoDbTableName": "VideoMetadata-dev",
    "PartSizeMb": 100,
    "PresignedUrlExpirationMinutes": 60
  }
}
```

## Client Upload Example (JavaScript)

```javascript
async function uploadLargeVideo(file) {
  // Step 1: Initiate
  const initRes = await fetch('/api/videos/initiate', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      fileName: file.name,
      fileSizeBytes: file.size,
      contentType: file.type
    })
  });
  const { videoId, totalParts, partSizeBytes } = await initRes.json();

  const completedParts = [];
  const batchSize = 50;

  for (let start = 1; start <= totalParts; start += batchSize) {
    const end = Math.min(start + batchSize - 1, totalParts);

    // Step 2: Get presigned URLs
    const urlsRes = await fetch(`/api/videos/${videoId}/presigned-urls`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ startPart: start, endPart: end })
    });
    const urls = await urlsRes.json();

    // Step 3: Upload parts in parallel
    const uploads = urls.map(async ({ partNumber, url }) => {
      const startByte = (partNumber - 1) * partSizeBytes;
      const endByte = Math.min(startByte + partSizeBytes, file.size);
      const blob = file.slice(startByte, endByte);

      const res = await fetch(url, { method: 'PUT', body: blob });
      const eTag = res.headers.get('ETag');
      completedParts.push({ partNumber, eTag });
    });

    await Promise.all(uploads);
  }

  // Step 4: Complete
  await fetch(`/api/videos/${videoId}/complete`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      parts: completedParts.sort((a, b) => a.partNumber - b.partNumber)
    })
  });
}
```

## Docker

```bash
docker build -t chunkstream .
docker run -p 8080:8080 \
  -e AWS__Region=us-east-1 \
  -e AWS__BucketName=my-bucket \
  -e AWS__DynamoDbTableName=VideoMetadata-dev \
  chunkstream
```
