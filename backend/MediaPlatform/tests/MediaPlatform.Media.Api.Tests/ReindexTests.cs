using MassTransit;
using MassTransit.Testing;
using MediaPlatform.Contracts.Search;
using MediaPlatform.Media.Api.Data;
using MediaPlatform.Media.Api.Entities;
using MediaPlatform.Media.Api.Messages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MediaPlatform.Media.Api.Tests;

/// <summary><c>--reindex</c>: <see cref="SearchIndexing.ReindexAsync"/> against SQLite and the in-memory harness.</summary>
public class ReindexTests : IAsyncDisposable
{
    private readonly SqliteMediaDb _db = new();
    private readonly ServiceProvider _provider;
    private readonly ITestHarness _harness;

    public ReindexTests()
    {
        _provider = new ServiceCollection()
            .AddLogging()
            .AddDbContext<MediaDbContext>(o => o.UseSqlite(_db.Connection))
            .AddMassTransitTestHarness()
            .BuildServiceProvider(true);

        // Resolve before the job runs: the harness only records messages from the moment it exists.
        _harness = _provider.GetRequiredService<ITestHarness>();
    }

    public async ValueTask DisposeAsync()
    {
        await _provider.DisposeAsync();
        _db.Dispose();
    }

    [Fact]
    public async Task Sends_every_ready_video_across_batches_with_its_likes_and_skips_the_rest()
    {
        const int readyCount = 501; // the job pages by 500, so this needs a second batch
        var ready = Enumerable.Range(0, readyCount)
            .Select(n => new Video { Title = $"Video {n}", Status = VideoStatus.Ready })
            .ToList();
        ready[0].Likes.AddRange([new VideoLike { UserId = Guid.NewGuid() }, new VideoLike { UserId = Guid.NewGuid() }]);
        var processing = new Video { Title = "processing", Status = VideoStatus.Processing };
        var failed = new Video { Title = "failed", Status = VideoStatus.Failed };

        await using (var db = _db.CreateContext())
        {
            db.Videos.AddRange(ready);
            db.Videos.AddRange(processing, failed);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await SearchIndexing.ReindexAsync(_provider, TestContext.Current.CancellationToken);

        var sent = _harness.Sent.Select<VideoIndexed>().Select(m => m.Context).ToList();
        Assert.All(sent, c => Assert.Equal(SearchQueues.Indexing, c.DestinationAddress!.AbsolutePath.Trim('/')));
        var ids = sent.Select(c => c.Message.Id).ToList();
        Assert.Equal(readyCount, ids.Count);
        Assert.Equal(ready.Select(v => v.Id).Order(), ids.Order()); // each Ready video exactly once
        Assert.DoesNotContain(processing.Id, ids);
        Assert.DoesNotContain(failed.Id, ids);
        Assert.Equal(2, sent.Single(c => c.Message.Id == ready[0].Id).Message.LikesCount);
        Assert.Equal(0, sent.Single(c => c.Message.Id == ready[1].Id).Message.LikesCount);
    }
}
