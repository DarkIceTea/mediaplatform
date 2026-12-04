using Elastic.Clients.Elasticsearch;
using MassTransit;
using MediaPlatform.Search.Api.Consumers;
using MediaPlatform.Search.Api.Indexing;
using MediaPlatform.Tests.Common;
using Microsoft.Extensions.DependencyInjection;

[assembly: AssemblyFixture(typeof(MediaPlatform.Search.Api.Tests.ElasticsearchFixture))]

namespace MediaPlatform.Search.Api.Tests;

/// <summary>
/// Hosts Search.Api in Development, so startup creates the indices and aliases. All test classes share
/// the same indices (aliases are global names), so each test tags its documents with a unique
/// <see cref="TestData.NewToken"/> and searches for it; assertions never depend on other tests' documents.
/// </summary>
public sealed class SearchApiFactory(ElasticsearchFixture elasticsearch) : ApiFactory<Program>
{
    protected override IEnumerable<KeyValuePair<string, string?>> Settings =>
        [new("ConnectionStrings:elasticsearch", elasticsearch.ConnectionString)];

    // No broker in tests: the in-memory harness hosts the same consumers on search-indexing.
    protected override void ConfigureTestServices(IServiceCollection services) =>
        services.AddMassTransitTestHarness(x => x.AddSearchIndexingConsumers());

    public ElasticsearchClient Elastic => Services.GetRequiredService<ElasticsearchClient>();

    /// <summary>Writes documents the way the consumers do (external version), then makes them searchable.</summary>
    public async Task SeedAsync(params SeedDocument[] documents)
    {
        var writer = Services.GetRequiredService<SearchDocumentWriter>();
        foreach (var d in documents)
            await writer.UpsertAsync(d.Index, d.Id, d.Document, d.OccurredAt, CancellationToken.None);
        await RefreshAsync();
    }

    public Task RefreshAsync() =>
        Elastic.Indices.RefreshAsync(Indices.Parse(string.Join(',', SearchIndices.All.Select(i => i.Alias))));
}

public sealed record SeedDocument(IndexDefinition Index, Guid Id, object Document, DateTime OccurredAt);

public static class TestData
{
    /// <summary>A single standard-analyzer token that no other test will produce, even fuzzily.</summary>
    public static string NewToken() => $"tok{Guid.NewGuid():N}"[..15];

    public static SeedDocument Post(string title, string content = "Body", DateTime? createdAt = null, Guid? id = null)
    {
        var postId = id ?? Guid.NewGuid();
        return new(SearchIndices.Posts, postId, new PostDocument(
            DocumentTypes.Post, postId, title, content, null, createdAt ?? DateTime.UtcNow,
            Guid.NewGuid(), "author", "Author", 0), DateTime.UtcNow);
    }

    public static SeedDocument Video(string title, string? description = null)
    {
        var id = Guid.NewGuid();
        return new(SearchIndices.Videos, id, new VideoDocument(
            DocumentTypes.Video, id, title, description, null, 12.5, 0, 0, DateTime.UtcNow,
            Guid.NewGuid(), "author", "Author"), DateTime.UtcNow);
    }

    public static SeedDocument User(string displayName, string? bio = null)
    {
        var id = Guid.NewGuid();
        return new(SearchIndices.Users, id, new UserDocument(
            DocumentTypes.User, id, $"user_{id:N}"[..15], displayName, null, bio, DateTime.UtcNow), DateTime.UtcNow);
    }
}
