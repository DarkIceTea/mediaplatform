using MassTransit;
using MediaPlatform.Content.Api.Data;
using MediaPlatform.Content.Api.Entities;
using MediaPlatform.Contracts.Search;
using Microsoft.EntityFrameworkCore;

namespace MediaPlatform.Content.Api.Messaging;

public static class SearchIndexing
{
    public static PostIndexed ToIndexed(this Post post, int likesCount) => new(
        post.Id, post.Title, post.Content, post.CoverImageUrl, post.CreatedAt,
        post.AuthorId, post.AuthorName, post.AuthorDisplayName, likesCount, DateTime.UtcNow);

    /// <summary>
    /// Sends a <see cref="PostIndexed"/> through the scoped send endpoint provider. With the EF Core
    /// bus outbox, the message is stored in the OutboxMessage table by the next SaveChangesAsync,
    /// in the same transaction as the post. Call it BEFORE SaveChangesAsync.
    /// </summary>
    public static async Task SendPostIndexedAsync(this ISendEndpointProvider provider, Post post, int likesCount)
    {
        var endpoint = await provider.GetSendEndpoint(SearchQueues.IndexingAddress);
        await endpoint.Send(post.ToIndexed(likesCount));
    }

    /// <summary>
    /// <c>--reindex</c>: sends every post to Search.Api. Bypasses the outbox on purpose (sends straight
    /// through the bus): the job only reads, and it is idempotent, so it can simply be run again.
    /// </summary>
    public static async Task ReindexAsync(IServiceProvider services, CancellationToken ct = default)
    {
        const int batchSize = 500;
        var bus = services.GetRequiredService<IBusControl>();
        await bus.StartAsync(ct);
        try
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ContentDbContext>();
            var endpoint = await bus.GetSendEndpoint(SearchQueues.IndexingAddress);

            var total = 0;
            while (true)
            {
                var batch = await db.Posts.AsNoTracking()
                    .OrderBy(p => p.Id)
                    .Skip(total)
                    .Take(batchSize)
                    .Select(p => new { Post = p, LikesCount = p.Likes.Count })
                    .ToListAsync(ct);

                if (batch.Count == 0) break;

                await endpoint.SendBatch(batch.Select(b => b.Post.ToIndexed(b.LikesCount)), ct);
                total += batch.Count;
            }

            Console.WriteLine($"✅ Sent {total} posts to {SearchQueues.Indexing}");
        }
        finally
        {
            await bus.StopAsync(CancellationToken.None);
        }
    }
}
