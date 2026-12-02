using System.Data.Common;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;
using Xunit;

namespace MediaPlatform.Tests.Common;

/// <summary>
/// One Postgres container per test assembly (register with <c>[assembly: AssemblyFixture(typeof(PostgresFixture))]</c>).
/// Each test class asks for its own database via <see cref="CreateDatabaseConnectionString"/>, so classes
/// don't see each other's rows; EF's Migrate() creates the database on first use.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    // Same major version family as Aspire's default Postgres image.
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public ValueTask InitializeAsync() => new(_container.StartAsync());

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    public string CreateDatabaseConnectionString(string prefix = "test")
    {
        var builder = new DbConnectionStringBuilder { ConnectionString = _container.GetConnectionString() };
        builder["Database"] = $"{prefix}_{Guid.NewGuid():N}";
        return builder.ConnectionString;
    }
}

/// <summary>One Redis container per test assembly.</summary>
public sealed class RedisFixture : IAsyncLifetime
{
    private readonly RedisContainer _container = new RedisBuilder("redis:7-alpine").Build();

    public ValueTask InitializeAsync() => new(_container.StartAsync());

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    public string ConnectionString => _container.GetConnectionString();
}
