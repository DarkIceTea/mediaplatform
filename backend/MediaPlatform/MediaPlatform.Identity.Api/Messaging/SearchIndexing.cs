using MassTransit;
using MediaPlatform.Contracts.Search;
using MediaPlatform.Identity.Api.Data;
using MediaPlatform.Identity.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace MediaPlatform.Identity.Api.Messaging;

public static class SearchIndexing
{
    /// <summary>Public profile only: never put Email (or anything from IdentityUser) in here.</summary>
    public static UserIndexed ToIndexed(this User user) => new(
        user.Id, user.UserName ?? string.Empty, user.DisplayName, user.AvatarUrl, user.Bio,
        user.CreatedAt, DateTime.UtcNow);

    /// <summary>
    /// Sends a <see cref="UserIndexed"/> through the EF Core bus outbox: the message is stored by the
    /// next SaveChangesAsync on <see cref="AuthDbContext"/>, in the same transaction as the user.
    /// </summary>
    public static async Task SendUserIndexedAsync(this ISendEndpointProvider provider, User user)
    {
        var endpoint = await provider.GetSendEndpoint(SearchQueues.IndexingAddress);
        await endpoint.Send(user.ToIndexed());
    }

    /// <summary><c>--reindex</c>: sends every user straight through the bus (read-only, idempotent).</summary>
    public static async Task ReindexAsync(IServiceProvider services, CancellationToken ct = default)
    {
        const int batchSize = 500;
        var bus = services.GetRequiredService<IBusControl>();
        await bus.StartAsync(ct);
        try
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            var endpoint = await bus.GetSendEndpoint(SearchQueues.IndexingAddress);

            var total = 0;
            while (true)
            {
                var batch = await db.Users.AsNoTracking()
                    .OrderBy(u => u.Id)
                    .Skip(total)
                    .Take(batchSize)
                    .ToListAsync(ct);

                if (batch.Count == 0) break;

                await endpoint.SendBatch(batch.Select(u => u.ToIndexed()), ct);
                total += batch.Count;
            }

            Console.WriteLine($"✅ Sent {total} users to {SearchQueues.Indexing}");
        }
        finally
        {
            await bus.StopAsync(CancellationToken.None);
        }
    }
}
