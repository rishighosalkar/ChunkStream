using Amazon.DynamoDBv2;
using Amazon.S3;
using ChunkStream.Configuration;
using ChunkStream.Services;

var builder = WebApplication.CreateBuilder(args);

// AWS Configuration
builder.Services.Configure<AwsSettings>(builder.Configuration.GetSection(AwsSettings.SectionName));

// AWS SDK clients
builder.Services.AddDefaultAWSOptions(builder.Configuration.GetAWSOptions());
builder.Services.AddAWSService<IAmazonS3>();
builder.Services.AddAWSService<IAmazonDynamoDB>();

// Application services
builder.Services.AddSingleton<IS3UploadService, S3UploadService>();
builder.Services.AddSingleton<IVideoMetadataService, VideoMetadataService>();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Allow large request bodies for metadata (not video data — that goes direct to S3)
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 10 * 1024 * 1024; // 10MB for API requests
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseAuthorization();
app.MapControllers();

app.Run();
