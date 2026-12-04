using MassTransit;
using MediaPlatform.Contracts.Search;
using MediaPlatform.Content.Api.Data;
using MediaPlatform.Tests.Common;
using Microsoft.Extensions.DependencyInjection;

[assembly: AssemblyFixture(typeof(PostgresFixture))]
[assembly: AssemblyFixture(typeof(RedisFixture))]
// Test classes share one Redis instance and the feed cache keys (posts_feed_p1_s10, ...) are global,
// so classes must not run in parallel or one class could read another's cached feed.
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]

namespace MediaPlatform.Content.Api.Tests;

public sealed class ContentApiFactory(PostgresFixture postgres, RedisFixture redis) : ApiFactory<Program>
{
    private readonly string _connectionString = postgres.CreateDatabaseConnectionString("blog");

    protected override IEnumerable<KeyValuePair<string, string?>> Settings =>
    [
        new("ConnectionStrings:blogdb", _connectionString),
        // allowAdmin lets tests FLUSHDB between classes.
        new("ConnectionStrings:redis", redis.ConnectionString + ",allowAdmin=true"),
    ];

    // Program.cs wires RabbitMQ from ConnectionStrings:messaging. The test harness replaces that
    // with the in-memory transport but keeps the same EF Core bus outbox, so sends still go
    // through OutboxMessage + SaveChangesAsync.
    protected override void ConfigureTestServices(IServiceCollection services) =>
        services.AddMassTransitTestHarness(x =>
        {
            x.AddEntityFrameworkOutbox<ContentDbContext>(o =>
            {
                o.UsePostgres();
                o.UseBusOutbox();
                o.QueryDelay = TimeSpan.FromMilliseconds(100);
            });

            // Stands in for Search.Api on queue:search-indexing. The outbox forwards the serialized
            // body, so harness.Sent can't match it by type; assert on harness.Consumed instead.
            x.AddConsumer<SearchIndexStub>().Endpoint(e => e.Name = SearchQueues.Indexing);
        });

    public sealed class SearchIndexStub : IConsumer<PostIndexed>
    {
        public Task Consume(ConsumeContext<PostIndexed> context) => Task.CompletedTask;
    }
}
