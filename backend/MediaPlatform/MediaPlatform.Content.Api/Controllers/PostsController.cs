using System.Security.Claims;
using MediaPlatform.Content.Api.Common;
using MediaPlatform.Content.Api.Data;
using MassTransit;
using MediaPlatform.Content.Api.Entities;
using MediaPlatform.Content.Api.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;

namespace MediaPlatform.Content.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class PostsController : ControllerBase
{
    private readonly ContentDbContext _context;
    private readonly IDistributedCache _cache;
    private readonly ISendEndpointProvider _sendEndpointProvider;

    public PostsController(ContentDbContext context, IDistributedCache cache, ISendEndpointProvider sendEndpointProvider)
    {
        _context = context;
        _cache = cache;
        _sendEndpointProvider = sendEndpointProvider;
    }

    [HttpGet]
    public async Task<IActionResult> GetPosts([FromQuery] GetPostsQuery request)
    {
        var (page, pageSize) = (request.Page, request.PageSize);
        var cacheKey = $"posts_feed_p{page}_s{pageSize}";

        var cachedData = await _cache.GetRecordAsync<PagedPostsResponse>(cacheKey);
        if (cachedData != null)
        {
            return Ok(cachedData);
        }
        
        var total = await _context.Posts.CountAsync();
        var items = await _context.Posts
            .AsNoTracking()
            .OrderByDescending(p => p.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new PostDto(
                p.Id, p.Title, p.Content, p.CoverImageUrl, p.CreatedAt,
                new AuthorDto(p.AuthorId, p.AuthorName, p.AuthorDisplayName)
            ))
            .ToListAsync();

        var response = new PagedPostsResponse(items, total, page, pageSize);

        await _cache.SetRecordAsync(cacheKey, response, TimeSpan.FromMinutes(2));

        return Ok(response);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetPostById(Guid id)
    {
        // The cache holds only the part every user shares (IsLiked is always false there).
        // IsLiked is per-user, so it is read separately and never cached.
        var cacheKey = $"post_{id}";

        var post = await _cache.GetRecordAsync<PostDto>(cacheKey);
        if (post == null)
        {
            post = await _context.Posts
                .AsNoTracking()
                .Where(p => p.Id == id)
                .Select(p => new PostDto(
                    p.Id, p.Title, p.Content, p.CoverImageUrl, p.CreatedAt,
                    new AuthorDto(p.AuthorId, p.AuthorName, p.AuthorDisplayName),
                    p.Likes.Count,
                    false
                ))
                .FirstOrDefaultAsync();

            if (post == null) return NotFound("Post not found");

            await _cache.SetRecordAsync(cacheKey, post, TimeSpan.FromMinutes(2));
        }

        var currentUserIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (currentUserIdStr == null) return Ok(post);

        var currentUserId = Guid.Parse(currentUserIdStr);
        var isLiked = await _context.PostLikes
            .AnyAsync(l => l.PostId == id && l.UserId == currentUserId);

        return Ok(post with { IsLiked = isLiked });
    }

    [Authorize]
    [HttpPost]
    public async Task<IActionResult> CreatePost([FromBody] CreatePostRequest request)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var userName = User.FindFirstValue(ClaimTypes.Name) ?? "";
        var displayName = User.FindFirstValue("displayName") ?? userName;

        var post = new Post
        {
            Title = request.Title,
            Content = request.Content,
            CoverImageUrl = request.CoverImageUrl,
            AuthorId = userId,
            AuthorName = userName,
            AuthorDisplayName = displayName
        };

        _context.Posts.Add(post);
        // Outbox: sent before SaveChangesAsync, stored in the same transaction as the post.
        await _sendEndpointProvider.SendPostIndexedAsync(post, likesCount: 0);
        await _context.SaveChangesAsync();

        await _cache.RemoveAsync("posts_feed_p1_s10");

        return CreatedAtAction(nameof(GetPostById), new { id = post.Id }, new { id = post.Id });
    }
    
    [Authorize]
    [HttpPost("{id:guid}/like")]
    public async Task<IActionResult> ToggleLike(Guid id)
    {
        var post = await _context.Posts.FindAsync(id);
        if (post == null) return NotFound("Post not found");

        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        var existingLike = await _context.PostLikes
            .FirstOrDefaultAsync(l => l.PostId == id && l.UserId == userId);
        var likesCount = await _context.PostLikes.CountAsync(l => l.PostId == id);

        bool isLiked;
        if (existingLike != null)
        {
            _context.PostLikes.Remove(existingLike);
            isLiked = false;
            likesCount--;
        }
        else
        {
            _context.PostLikes.Add(new PostLike { PostId = id, UserId = userId });
            isLiked = true;
            likesCount++;
        }

        // The index keeps LikesCount for sorting by popularity. Two concurrent likes can leave it
        // off by one until the next like or a --reindex; acceptable for a search ranking signal.
        await _sendEndpointProvider.SendPostIndexedAsync(post, likesCount);
        await _context.SaveChangesAsync();

        await _cache.RemoveAsync($"post_{id}");

        return Ok(new LikeStatusResponse(isLiked, likesCount));
    }
}

public sealed class GetPostsQuery
{
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 10;
}

public record PagedPostsResponse(List<PostDto> Items, int TotalCount, int Page, int PageSize);
public record CreatePostRequest(string Title, string Content, string? CoverImageUrl);
public record AuthorDto(Guid Id, string UserName, string DisplayName);
public record LikeStatusResponse(bool IsLiked, int LikesCount);
public record PostDto(
    Guid Id,
    string Title,
    string Content,
    string? CoverImageUrl,
    DateTime CreatedAt,
    AuthorDto Author,
    int LikesCount = 0,
    bool IsLiked = false
);