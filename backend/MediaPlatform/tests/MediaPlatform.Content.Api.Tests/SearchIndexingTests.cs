using System.Net.Http.Json;
using MassTransit.Testing;
using MediaPlatform.Content.Api.Controllers;
using MediaPlatform.Contracts.Search;
using MediaPlatform.Tests.Common;

namespace MediaPlatform.Content.Api.Tests;

/// <summary>
/// PostIndexed goes through the EF Core bus outbox: the controller's Send is stored by SaveChangesAsync
/// and the outbox delivery service hands it to the (in-memory) bus, where a stub consumer on queue:search-indexing receives it.
/// </summary>
public class SearchIndexingTests(ContentApiFactory factory) : IClassFixture<ContentApiFactory>
{
    private readonly TestUser _author = TestUser.Create("indexer");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Resolve before the first request: the harness only records messages from the moment it is
    // created, and the outbox may deliver before a lazily resolved harness exists.
    private readonly ITestHarness _harness = factory.Services.GetTestHarness();

    private async Task<Guid> CreatePostAsync(HttpClient client, string title)
    {
        var response = await client.PostAsJsonAsync("/api/posts", new CreatePostRequest(title, "Body", null), Ct);
        response.EnsureSuccessStatusCode();
        return (await response.ReadJsonAsync<CreatedResponse>()).Id;
    }

    [Fact]
    public async Task Creating_a_post_sends_PostIndexed_to_the_search_queue()
    {
        var id = await CreatePostAsync(factory.CreateClientFor(_author), "Indexed post");

        Assert.True(await Eventually.TrueAsync(() => _harness.Consumed.Select<PostIndexed>(m => m.Context.Message.Id == id).Any(), Ct));
        var sent = _harness.Consumed.Select<PostIndexed>(m => m.Context.Message.Id == id).Single().Context;

        Assert.Equal(SearchQueues.Indexing, sent.DestinationAddress!.AbsolutePath.Trim('/'));
        Assert.Equal("Indexed post", sent.Message.Title);
        Assert.Equal(_author.Id, sent.Message.AuthorId);
        Assert.Equal(_author.UserName, sent.Message.AuthorName);
        Assert.Equal(_author.DisplayName, sent.Message.AuthorDisplayName);
        Assert.Equal(0, sent.Message.LikesCount);
    }

    [Fact]
    public async Task Toggling_a_like_sends_PostIndexed_with_the_new_likes_count()
    {
        var id = await CreatePostAsync(factory.CreateClientFor(_author), "Liked post");
        var reader = factory.CreateClientFor(TestUser.Create("reader"));

        (await reader.PostAsync($"/api/posts/{id}/like", null, Ct)).EnsureSuccessStatusCode();   // like
        (await reader.PostAsync($"/api/posts/{id}/like", null, Ct)).EnsureSuccessStatusCode();   // unlike

        IEnumerable<PostIndexed> Messages() => _harness.Consumed.Select<PostIndexed>(m => m.Context.Message.Id == id)
            .Select(m => m.Context.Message);
        Assert.True(await Eventually.TrueAsync(() => Messages().Count() == 3, Ct));

        // Delivery order isn't guaranteed; Search.Api orders by OccurredAt (external version), so do the same.
        Assert.Equal([0, 1, 0], Messages().OrderBy(m => m.OccurredAt).Select(m => m.LikesCount));
    }

    private sealed record CreatedResponse(Guid Id);
}
