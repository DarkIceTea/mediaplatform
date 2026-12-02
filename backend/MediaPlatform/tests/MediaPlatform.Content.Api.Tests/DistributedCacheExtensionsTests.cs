using MediaPlatform.Content.Api.Common;
using MediaPlatform.Content.Api.Controllers;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace MediaPlatform.Content.Api.Tests;

public class DistributedCacheExtensionsTests
{
    private readonly IDistributedCache _cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

    [Fact]
    public async Task Record_round_trips_through_json()
    {
        var post = new PostDto(Guid.NewGuid(), "Title", "Body", null, DateTime.UtcNow,
            new AuthorDto(Guid.NewGuid(), "john", "John"), LikesCount: 3, IsLiked: true);

        await _cache.SetRecordAsync("key", post);
        var cached = await _cache.GetRecordAsync<PostDto>("key");

        Assert.Equal(post, cached);
    }

    [Fact]
    public async Task Missing_key_returns_default() =>
        Assert.Null(await _cache.GetRecordAsync<PostDto>("missing"));

    [Fact]
    public async Task Record_expires_after_absolute_ttl()
    {
        await _cache.SetRecordAsync("short", "value", absoluteExpireTime: TimeSpan.FromMilliseconds(50));

        await Task.Delay(200, TestContext.Current.CancellationToken);

        Assert.Null(await _cache.GetRecordAsync<string>("short"));
    }
}
