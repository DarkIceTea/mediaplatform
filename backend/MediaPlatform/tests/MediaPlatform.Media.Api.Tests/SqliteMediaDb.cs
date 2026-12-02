using MediaPlatform.Media.Api.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MediaPlatform.Media.Api.Tests;

/// <summary>
/// In-memory SQLite database that lives as long as this object (the connection stays open).
/// Real relational behaviour (keys, FKs, translation) without Docker, for fast controller/consumer tests.
/// </summary>
public sealed class SqliteMediaDb : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public SqliteConnection Connection => _connection;

    public SqliteMediaDb()
    {
        _connection.Open();
        using var db = CreateContext();
        db.Database.EnsureCreated();
    }

    public DbContextOptions<MediaDbContext> Options =>
        new DbContextOptionsBuilder<MediaDbContext>().UseSqlite(_connection).Options;

    public MediaDbContext CreateContext() => new(Options);

    public void Dispose() => _connection.Dispose();
}
