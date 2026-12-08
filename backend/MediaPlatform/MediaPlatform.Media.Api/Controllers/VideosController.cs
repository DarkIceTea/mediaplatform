using System.Security.Claims;
using MediaPlatform.Media.Api.Data;
using MediaPlatform.Media.Api.Entities;
using MediaPlatform.Media.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MassTransit; 
using MediaPlatform.Media.Api.Messages;

namespace MediaPlatform.Media.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class VideosController : ControllerBase
{
    private readonly MediaDbContext _context;
    private readonly ISendEndpointProvider _sendEndpointProvider;
    private readonly IFileStorageService _fileStorage;

    public VideosController(MediaDbContext context, ISendEndpointProvider sendEndpointProvider, IFileStorageService fileStorage)
    {
        _context = context;
        _sendEndpointProvider = sendEndpointProvider;
        _fileStorage = fileStorage;
    }

    [HttpGet]
    public async Task<IActionResult> GetVideos([FromQuery] GetVideosQuery request)
    {
        var (page, pageSize) = (request.Page, request.PageSize);
        var query = _context.Videos.AsNoTracking().Where(v => v.Status == VideoStatus.Ready).OrderByDescending(v => v.CreatedAt);
        var total = await query.CountAsync();
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize)
            .Select(v => new VideoDto(
                v.Id, v.Title, v.Description, v.VideoUrl, v.ThumbnailUrl, v.DurationSeconds, v.ViewsCount, v.CreatedAt,
                new AuthorDto(v.AuthorId, v.AuthorName, v.AuthorDisplayName)
            )).ToListAsync();

        return Ok(new { items, totalCount = total, page, pageSize });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetVideoById(Guid id)
    {
        var currentUserIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        Guid? currentUserId = currentUserIdStr != null ? Guid.Parse(currentUserIdStr) : null;

        // Atomic increment in the database (UPDATE ... SET views = views + 1): a read-modify-write
        // in memory loses views when requests for the same video arrive at the same time.
        var updated = await _context.Videos
            .Where(v => v.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.ViewsCount, v => v.ViewsCount + 1));

        if (updated == 0) return NotFound("Video not found");

        // One query: likes are counted and checked in SQL (COUNT / EXISTS), never loaded as rows.
        var video = await _context.Videos
            .AsNoTracking()
            .Where(v => v.Id == id)
            .Select(v => new VideoDto(
                v.Id, v.Title, v.Description, v.VideoUrl, v.ThumbnailUrl,
                v.DurationSeconds, v.ViewsCount, v.CreatedAt,
                new AuthorDto(v.AuthorId, v.AuthorName, v.AuthorDisplayName),
                v.Likes.Count(),
                currentUserId != null && v.Likes.Any(l => l.UserId == currentUserId.Value)
            ))
            .FirstOrDefaultAsync();

        // Deleted between the two statements.
        if (video == null) return NotFound("Video not found");

        return Ok(video);
    }

    [Authorize]
    [HttpPost("upload")]
    [RequestSizeLimit(500 * 1024 * 1024)]
    public async Task<IActionResult> UploadVideo([FromForm] UploadVideoRequest request)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var userName = User.FindFirstValue(ClaimTypes.Name) ?? "";
        var displayName = User.FindFirstValue("displayName") ?? userName;

        var video = new Video
        {
            Title = request.Title,
            Description = request.Description,
            AuthorId = userId,
            AuthorName = userName,
            AuthorDisplayName = displayName,
            Status = VideoStatus.Processing
        };

        // 1. Stage the raw file in shared object storage (not on this pod's disk),
        //    so any consumer instance can pick it up, and it survives restarts/retries.
        var storageKey = $"{video.Id}{Path.GetExtension(request.File.FileName)}";
        await using (var stream = request.File.OpenReadStream())
        {
            await _fileStorage.UploadRawAsync(stream, storageKey, request.File.ContentType, HttpContext.RequestAborted);
        }

        // 2. Persist the row and hand off to the processing queue, atomically: with the EF Core
        //    bus outbox, Send only stores the message, and SaveChangesAsync commits it together
        //    with the row. A background service then delivers it to the broker.
        _context.Videos.Add(video);
        var sendEndpoint = await _sendEndpointProvider.GetSendEndpoint(new Uri($"queue:{MessagingQueues.VideoProcessing}"));
        await sendEndpoint.Send(new VideoUploadedEvent(video.Id, storageKey, request.File.FileName, request.File.ContentType));
        await _context.SaveChangesAsync();

        return Accepted(new { id = video.Id, message = "Video send to Queue and processing" });
    }
    
    [Authorize]
    [HttpPost("{id:guid}/like")]
    public async Task<IActionResult> ToggleLike(Guid id)
    {
        var video = await _context.Videos.FindAsync(id);
        if (video == null) return NotFound("Video not found");

        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        var existingLike = await _context.VideoLikes
            .FirstOrDefaultAsync(l => l.VideoId == id && l.UserId == userId);
        var likesCount = await _context.VideoLikes.CountAsync(l => l.VideoId == id);

        bool isLiked;
        if (existingLike != null)
        {
            _context.VideoLikes.Remove(existingLike);
            isLiked = false;
            likesCount--;
        }
        else
        {
            _context.VideoLikes.Add(new VideoLike { VideoId = id, UserId = userId });
            isLiked = true;
            likesCount++;
        }

        // Outbox: stored with the like. Views are not pushed on every GetVideoById (too chatty);
        // ViewsCount in the index catches up on the next like or --reindex.
        await _sendEndpointProvider.SendVideoIndexedAsync(video, likesCount);
        await _context.SaveChangesAsync();

        return Ok(new LikeStatusResponse(isLiked, likesCount));
    }
}

public sealed class GetVideosQuery
{
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 12;
}

public record UploadVideoRequest(string Title, string? Description, IFormFile File);
public record AuthorDto(Guid Id, string UserName, string DisplayName);
public record LikeStatusResponse(bool IsLiked, int LikesCount);
public record VideoDto(
    Guid Id,
    string Title,
    string? Description,
    string VideoUrl,
    string? ThumbnailUrl,
    double DurationSeconds,
    long ViewsCount,
    DateTime CreatedAt,
    AuthorDto Author,
    int LikesCount = 0,
    bool IsLiked = false
);