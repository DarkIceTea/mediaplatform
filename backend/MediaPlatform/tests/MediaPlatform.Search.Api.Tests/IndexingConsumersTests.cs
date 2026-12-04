using System.Text.Json.Nodes;
using MassTransit;
using MassTransit.Testing;
using MediaPlatform.Contracts.Search;
using MediaPlatform.Search.Api.Indexing;
using MediaPlatform.Tests.Common;

namespace MediaPlatform.Search.Api.Tests;

/// <summary>
/// Messages go through the real consumers on queue:search-indexing (in-memory transport) into Elasticsearch.
/// Every document field must fit the strict mappings, so these also catch DTO/mapping drift.
/// </summary>
public class IndexingConsumersTests(SearchApiFactory factory) : IClassFixture<SearchApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Resolve before sending: the harness only records messages from the moment it exists.
    private readonly ITestHarness _harness = factory.Services.GetTestHarness();

    private async Task SendAsync<T>(T message) where T : class
    {
        var endpoint = await _harness.Bus.GetSendEndpoint(SearchQueues.IndexingAddress);
        await endpoint.Send(message, Ct);
    }

    /// <summary>GET is realtime in Elasticsearch, so no refresh is needed to read the stored document.</summary>
    private async Task<(JsonObject? Source, long? Version)> GetAsync(IndexDefinition index, Guid id)
    {
        var response = await factory.Elastic.GetAsync<JsonObject>(index.Alias, id.ToString(), Ct);
        return response.Found ? (response.Source, response.Version) : (null, null);
    }

    private Task<bool> IndexedAsync(IndexDefinition index, Guid id, Func<JsonObject, bool>? where = null) =>
        Eventually.TrueAsync(async () =>
        {
            var (source, _) = await GetAsync(index, id);
            return source is not null && (where?.Invoke(source) ?? true);
        }, Ct);

    [Fact]
    public async Task PostIndexed_stores_the_whole_post_with_the_event_time_as_version()
    {
        var occurredAt = DateTime.UtcNow;
        var message = new PostIndexed(Guid.NewGuid(), "Title", "Content", "https://cdn.example.com/c.png",
            DateTime.UtcNow.AddMinutes(-5), Guid.NewGuid(), "alice", "Alice", 7, occurredAt);

        await SendAsync(message);

        Assert.True(await IndexedAsync(SearchIndices.Posts, message.Id));
        var (source, version) = await GetAsync(SearchIndices.Posts, message.Id);
        Assert.Equal(occurredAt.Ticks, version);
        Assert.Equal("post", source!["type"]!.GetValue<string>());
        Assert.Equal("Title", source["title"]!.GetValue<string>());
        Assert.Equal("https://cdn.example.com/c.png", source["coverImageUrl"]!.GetValue<string>());
        Assert.Equal(message.AuthorId.ToString(), source["authorId"]!.GetValue<string>());
        Assert.Equal("Alice", source["authorDisplayName"]!.GetValue<string>());
        Assert.Equal(7, source["likesCount"]!.GetValue<int>());
    }

    [Fact]
    public async Task VideoIndexed_stores_the_video()
    {
        var message = new VideoIndexed(Guid.NewGuid(), "Clip", null, "https://cdn.example.com/t.jpg", 42.5,
            1000, 3, DateTime.UtcNow, Guid.NewGuid(), "bob", "Bob", DateTime.UtcNow);

        await SendAsync(message);

        Assert.True(await IndexedAsync(SearchIndices.Videos, message.Id));
        var (source, _) = await GetAsync(SearchIndices.Videos, message.Id);
        Assert.Equal("video", source!["type"]!.GetValue<string>());
        Assert.Equal(42.5, source["durationSeconds"]!.GetValue<double>());
        Assert.Equal(1000, source["viewsCount"]!.GetValue<long>());
    }

    [Fact]
    public async Task UserIndexed_stores_the_public_profile()
    {
        var message = new UserIndexed(Guid.NewGuid(), "carol", "Carol", null, "Bio", DateTime.UtcNow, DateTime.UtcNow);

        await SendAsync(message);

        Assert.True(await IndexedAsync(SearchIndices.Users, message.Id));
        var (source, _) = await GetAsync(SearchIndices.Users, message.Id);
        Assert.Equal("user", source!["type"]!.GetValue<string>());
        Assert.Equal("carol", source["userName"]!.GetValue<string>());
        Assert.Equal("Bio", source["bio"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_newer_message_replaces_the_document()
    {
        var id = Guid.NewGuid();
        var first = Post(id, "Old title", likes: 0, DateTime.UtcNow.AddSeconds(-10));
        await SendAsync(first);
        Assert.True(await IndexedAsync(SearchIndices.Posts, id));

        await SendAsync(first with { Title = "New title", LikesCount = 1, OccurredAt = DateTime.UtcNow });

        Assert.True(await IndexedAsync(SearchIndices.Posts, id, s => s["title"]!.GetValue<string>() == "New title"));
    }

    [Fact]
    public async Task A_late_older_message_is_skipped_without_failing()
    {
        var id = Guid.NewGuid();
        var newer = Post(id, "Newer", likes: 5, DateTime.UtcNow);
        await SendAsync(newer);
        Assert.True(await IndexedAsync(SearchIndices.Posts, id));

        // Redelivered or reordered message from before the newer one (Elasticsearch answers 409).
        var older = newer with { Title = "Older", LikesCount = 4, OccurredAt = newer.OccurredAt.AddSeconds(-30) };
        await SendAsync(older);
        Assert.True(await Eventually.TrueAsync(
            () => _harness.Consumed.Select<PostIndexed>(m => m.Context.Message.Id == id && m.Context.Message.Title == "Older").Any(), Ct));

        // Not an error: no exception, so no retries and nothing in search-indexing_error.
        Assert.All(_harness.Consumed.Select<PostIndexed>(m => m.Context.Message.Id == id), m => Assert.Null(m.Exception));
        var (source, version) = await GetAsync(SearchIndices.Posts, id);
        Assert.Equal("Newer", source!["title"]!.GetValue<string>());
        Assert.Equal(newer.OccurredAt.Ticks, version);
    }

    private static PostIndexed Post(Guid id, string title, int likes, DateTime occurredAt) =>
        new(id, title, "Content", null, DateTime.UtcNow, Guid.NewGuid(), "alice", "Alice", likes, occurredAt);
}
