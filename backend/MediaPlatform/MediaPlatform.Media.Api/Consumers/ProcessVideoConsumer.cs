using MassTransit;
using MediaPlatform.Media.Api.Data;
using MediaPlatform.Media.Api.Entities;
using MediaPlatform.Media.Api.Messages;
using MediaPlatform.Media.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xabe.FFmpeg;

namespace MediaPlatform.Media.Api.Consumers;

public class ProcessVideoConsumer : IConsumer<VideoUploadedEvent>
{
    /// <summary>Number of retries after the first attempt (total attempts = RetryLimit + 1).</summary>
    public const int RetryLimit = 3;
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);

    private readonly MediaDbContext _dbContext;
    private readonly IFileStorageService _fileStorage;
    private readonly ILogger<ProcessVideoConsumer> _logger;

    public ProcessVideoConsumer(
        MediaDbContext dbContext,
        IFileStorageService fileStorage,
        ILogger<ProcessVideoConsumer> logger)
    {
        _dbContext = dbContext;
        _fileStorage = fileStorage;
        _logger = logger;
    }

    public async Task Consume(ConsumeContext<VideoUploadedEvent> context)
    {
        var message = context.Message;
        var ct = context.CancellationToken;
        var attempt = context.GetRetryAttempt();

        _logger.LogInformation("Processing video {VideoId} (attempt {Attempt}/{Total})", message.VideoId, attempt + 1, RetryLimit + 1);

        var video = await _dbContext.Videos.FindAsync([message.VideoId], ct);
        if (video == null)
        {
            _logger.LogWarning("Video {VideoId} not found, discarding raw upload", message.VideoId);
            await TryDeleteRawAsync(message.StorageKey);
            return;
        }

        // Idempotency: a redelivered message for an already processed video does no work again.
        // A Ready video still re-sends VideoIndexed: if the process died after saving Ready but
        // before the send below, the message was never acked, so this redelivery completes it.
        if (video.Status != VideoStatus.Processing)
        {
            _logger.LogInformation("Video {VideoId} already in state {Status}, skipping", video.Id, video.Status);
            await SendIndexedAsync(context, video, ct);
            return;
        }

        // Per-attempt working directory: every retry starts from a fresh copy of the raw file.
        var workDir = Path.Combine(Path.GetTempPath(), "video-processing", $"{message.VideoId:N}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workDir);
        var inputPath = Path.Combine(workDir, "input" + Path.GetExtension(message.OriginalFileName));
        var thumbnailPath = Path.Combine(workDir, "thumb.jpg");

        try
        {
            await _fileStorage.DownloadRawToFileAsync(message.StorageKey, inputPath, ct);

            var mediaInfo = await FFmpeg.GetMediaInfo(inputPath, ct);
            video.DurationSeconds = mediaInfo.Duration.TotalSeconds;

            var snapshotTime = TimeSpan.FromSeconds(Math.Min(1, video.DurationSeconds));
            var conversion = await FFmpeg.Conversions.FromSnippet.Snapshot(inputPath, thumbnailPath, snapshotTime);
            await conversion.Start(ct);

            await using (var thumbStream = File.OpenRead(thumbnailPath))
            {
                video.ThumbnailUrl = await _fileStorage.UploadFileAsync(thumbStream, $"{message.VideoId}.jpg", "image/jpeg");
            }

            await using (var videoStream = File.OpenRead(inputPath))
            {
                var contentType = string.IsNullOrWhiteSpace(message.ContentType) ? "video/mp4" : message.ContentType;
                video.VideoUrl = await _fileStorage.UploadFileAsync(videoStream, message.OriginalFileName, contentType);
            }

            video.Status = VideoStatus.Ready;
            await _dbContext.SaveChangesAsync(ct);

            await TryDeleteRawAsync(message.StorageKey);
            _logger.LogInformation("Video {VideoId} processed successfully", video.Id);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Host is shutting down: not a processing failure. The message is returned
            // to the queue and the raw file is still in storage, so another instance resumes it.
            throw;
        }
        catch (Exception ex) when (attempt < RetryLimit)
        {
            _logger.LogWarning(ex, "Processing video {VideoId} failed on attempt {Attempt}, will retry", video.Id, attempt + 1);
            throw;
        }
        catch (Exception ex)
        {
            // Last attempt: record the failure and clean up. Not rethrown — the raw file is gone,
            // so moving the message to the error queue would leave something that can never succeed.
            _logger.LogError(ex, "Processing video {VideoId} failed after {Total} attempts", video.Id, RetryLimit + 1);
            video.Status = VideoStatus.Failed;
            await _dbContext.SaveChangesAsync(CancellationToken.None);
            await TryDeleteRawAsync(message.StorageKey);
        }
        finally
        {
            TryDeleteDirectory(workDir);
        }

        // Outside the try on purpose: a failed send must not mark a processed video as Failed.
        // It throws, MassTransit retries, and the redelivery takes the "already Ready" path above.
        // No consumer outbox here: it would keep a DB transaction open for the whole download +
        // FFmpeg run. Save first, then send; an unacked message covers a crash in between.
        await SendIndexedAsync(context, video, ct);
    }

    private async Task SendIndexedAsync(ConsumeContext context, Video video, CancellationToken ct)
    {
        var likesCount = await _dbContext.VideoLikes.CountAsync(l => l.VideoId == video.Id, ct);
        await context.SendVideoIndexedAsync(video, likesCount);
    }

    private async Task TryDeleteRawAsync(string storageKey)
    {
        try
        {
            await _fileStorage.DeleteRawAsync(storageKey, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to delete raw upload {StorageKey}", storageKey);
        }
    }

    private void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to clean up working directory {Path}", path);
        }
    }
}
