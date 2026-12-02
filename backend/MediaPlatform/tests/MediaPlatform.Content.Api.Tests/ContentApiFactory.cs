using MediaPlatform.Tests.Common;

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
}
