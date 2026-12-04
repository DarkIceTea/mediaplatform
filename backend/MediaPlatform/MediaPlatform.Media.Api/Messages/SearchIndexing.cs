using MassTransit;
using MediaPlatform.Contracts.Search;
using MediaPlatform.Media.Api.Data;
using MediaPlatform.Media.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace MediaPlatform.Media.Api.Messages;

public static class SearchIndexing
{
    public static VideoIndexed ToIndexed(this Video video, int likesCount) => new(
        video.Id, video.Title, video.Description, video.ThumbnailUrl, video.DurationSeconds,
        video.ViewsCount, likesCount, video.CreatedAt,
        video.AuthorId, video.AuthorName, video.AuthorDisplayName, DateTime.UtcNow);

    /// <summary>
    /// Sends a <see cref="VideoIndexed"/>. Only Ready videos are searchable, so other states are ignored.
    /// In a controller this goes through the EF Core bus outbox (call it before SaveChangesAsync);
    /// in a consumer it goes through the ConsumeContext.
    /// </summary>
    public static async Task SendVideoIndexedAsync(this ISendEndpointProvider provider, Video video, int likesCount)
    {
        if (video.Status != VideoStatus.Ready) return;

        var endpoint = await provider.GetSendEndpoint(SearchQueues.IndexingAddress);
        await endpoint.Send(video.ToIndexed(likesCount));
    }

    /// <summary>
    /// <c>--reindex</c>: sends every Ready video to Search.Api straight through the bus (no outbox:
    /// the job only reads and is idempotent). Starting the bus also starts the video-processing
    /// endpoint for the job's lifetime; that's harmless, any instance may process uploads.
    /// </summary>
    public static async Task ReindexAsync(IServiceProvider services, CancellationToken ct = default)
    {
        const int batchSize = 500;
        var bus = services.GetRequiredService<IBusControl>();
        await bus.StartAsync(ct);
        try
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
            var endpoint = await bus.GetSendEndpoint(SearchQueues.IndexingAddress);

            var total = 0;
            while (true)
            {
                var batch = await db.Videos.AsNoTracking()
                    .Where(v => v.Status == VideoStatus.Ready)
                    .OrderBy(v => v.Id)
                    .Skip(total)
                    .Take(batchSize)
                    .Select(v => new { Video = v, LikesCount = v.Likes.Count })
                    .ToListAsync(ct);

                if (batch.Count == 0) break;

                await endpoint.SendBatch(batch.Select(b => b.Video.ToIndexed(b.LikesCount)), ct);
                total += batch.Count;
            }

            Console.WriteLine($"✅ Sent {total} videos to {SearchQueues.Indexing}");
        }
        finally
        {
            await bus.StopAsync(CancellationToken.None);
        }
    }
}
