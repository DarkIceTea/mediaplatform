using System.Net;
using System.Net.Http.Json;
using MediaPlatform.Content.Api.Controllers;
using MediaPlatform.Tests.Common;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace MediaPlatform.Content.Api.Tests;

public class PostsEndpointsTests : IClassFixture<ContentApiFactory>, IAsyncLifetime
{
    private readonly ContentApiFactory _factory;
    private readonly TestUser _author = TestUser.Create("author");
    private readonly HttpClient _authorClient;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public PostsEndpointsTests(ContentApiFactory factory)
    {
        _factory = factory;
        _authorClient = factory.CreateClientFor(_author);
    }

    // Each test starts with an empty cache, so feed assertions see the database, not a previous test's response.
    public async ValueTask InitializeAsync()
    {
        var redis = _factory.Services.GetRequiredService<IConnectionMultiplexer>();
        foreach (var server in redis.GetServers())
            await server.FlushDatabaseAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task<Guid> CreatePostAsync(string title = "Hello", HttpClient? client = null)
    {
        var response = await (client ?? _authorClient).PostAsJsonAsync("/api/posts", new CreatePostRequest(title, "Body", null), Ct);
        response.EnsureSuccessStatusCode();
        return (await response.ReadJsonAsync<CreatedResponse>()).Id;
    }

    [Fact]
    public async Task Create_without_cookie_returns_401()
    {
        var response = await _factory.CreateAnonymousClient()
            .PostAsJsonAsync("/api/posts", new CreatePostRequest("T", "B", null), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Create_returns_201_and_copies_author_from_jwt_claims()
    {
        var response = await _authorClient.PostAsJsonAsync("/api/posts",
            new CreatePostRequest("My post", "Content", "https://cdn.example.com/c.png"), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.ReadJsonAsync<CreatedResponse>()).Id;
        Assert.EndsWith($"/{id}", response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);

        var post = await _factory.CreateAnonymousClient().GetFromJsonAsync<PostDto>($"/api/posts/{id}", Ct);
        Assert.NotNull(post);
        Assert.Equal("My post", post.Title);
        Assert.Equal("https://cdn.example.com/c.png", post.CoverImageUrl);
        Assert.Equal(new AuthorDto(_author.Id, _author.UserName, _author.DisplayName), post.Author);
        Assert.Equal(0, post.LikesCount);
        Assert.False(post.IsLiked);
    }

    [Fact]
    public async Task Create_with_invalid_body_returns_camelCase_validation_errors()
    {
        var response = await _authorClient.PostAsJsonAsync("/api/posts",
            new { title = "", content = "", coverImageUrl = "javascript:alert(1)" }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await response.ReadValidationErrorsAsync();
        Assert.Equivalent(new[] { "title", "content", "coverImageUrl" }, errors.Keys, strict: true);
    }

    [Fact]
    public async Task Get_unknown_post_returns_404()
    {
        var response = await _authorClient.GetAsync($"/api/posts/{Guid.NewGuid()}", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Feed_is_paged_newest_first()
    {
        var ids = new List<Guid>();
        for (var i = 0; i < 3; i++) ids.Add(await CreatePostAsync($"Paged {i}"));

        var page = await _authorClient.GetFromJsonAsync<PagedPostsResponse>("/api/posts?page=1&pageSize=2", Ct);

        Assert.NotNull(page);
        Assert.Equal(2, page.Items.Count);
        Assert.True(page.TotalCount >= 3);
        Assert.Equal([ids[2], ids[1]], page.Items.Select(p => p.Id));
    }

    [Fact]
    public async Task Creating_a_post_invalidates_the_default_feed_page()
    {
        await _authorClient.GetAsync("/api/posts", Ct); // warms posts_feed_p1_s10

        var id = await CreatePostAsync("Fresh");
        var feed = await _authorClient.GetFromJsonAsync<PagedPostsResponse>("/api/posts", Ct);

        Assert.Contains(feed!.Items, p => p.Id == id);
    }

    [Fact]
    public async Task Other_feed_pages_stay_cached_after_create()
    {
        // Documents the known trade-off (backend CLAUDE.md): CreatePost only evicts posts_feed_p1_s10,
        // so other page/size combinations are stale until their 2-minute TTL expires.
        // If invalidation is improved, flip this assertion.
        await _authorClient.GetAsync("/api/posts?page=1&pageSize=5", Ct);

        var id = await CreatePostAsync("Not yet visible");
        var feed = await _authorClient.GetFromJsonAsync<PagedPostsResponse>("/api/posts?page=1&pageSize=5", Ct);

        Assert.DoesNotContain(feed!.Items, p => p.Id == id);
    }

    [Fact]
    public async Task Invalid_paging_returns_400()
    {
        var response = await _authorClient.GetAsync("/api/posts?page=0&pageSize=1000", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await response.ReadValidationErrorsAsync();
        Assert.Equivalent(new[] { "page", "pageSize" }, errors.Keys, strict: true);
    }

    [Fact]
    public async Task Like_toggles_and_is_reflected_per_user()
    {
        var postId = await CreatePostAsync();
        var reader = TestUser.Create("reader");
        var readerClient = _factory.CreateClientFor(reader);

        var liked = await (await readerClient.PostAsync($"/api/posts/{postId}/like", null, Ct)).ReadJsonAsync<LikeStatusResponse>();
        Assert.Equal(new LikeStatusResponse(true, 1), liked);

        var asReader = await readerClient.GetFromJsonAsync<PostDto>($"/api/posts/{postId}", Ct);
        var asAuthor = await _authorClient.GetFromJsonAsync<PostDto>($"/api/posts/{postId}", Ct);
        Assert.True(asReader!.IsLiked);
        Assert.False(asAuthor!.IsLiked);
        Assert.Equal(1, asAuthor.LikesCount);

        var unliked = await (await readerClient.PostAsync($"/api/posts/{postId}/like", null, Ct)).ReadJsonAsync<LikeStatusResponse>();
        Assert.Equal(new LikeStatusResponse(false, 0), unliked);
    }

    [Fact]
    public async Task Cached_post_never_leaks_another_users_like()
    {
        var postId = await CreatePostAsync();
        var reader = TestUser.Create("reader");
        var readerClient = _factory.CreateClientFor(reader);
        await readerClient.PostAsync($"/api/posts/{postId}/like", null, Ct);

        // The reader's request fills the cache; the others must still get their own IsLiked.
        var asReader = await readerClient.GetFromJsonAsync<PostDto>($"/api/posts/{postId}", Ct);
        var redis = _factory.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        Assert.True(await redis.KeyExistsAsync($"post_{postId}"));

        var asAuthor = await _authorClient.GetFromJsonAsync<PostDto>($"/api/posts/{postId}", Ct);
        var asAnonymous = await _factory.CreateAnonymousClient().GetFromJsonAsync<PostDto>($"/api/posts/{postId}", Ct);

        Assert.True(asReader!.IsLiked);
        Assert.False(asAuthor!.IsLiked);
        Assert.False(asAnonymous!.IsLiked);
        Assert.Equal(1, asAnonymous.LikesCount);
    }

    [Fact]
    public async Task Like_invalidates_the_cached_post()
    {
        var postId = await CreatePostAsync();
        var before = await _authorClient.GetFromJsonAsync<PostDto>($"/api/posts/{postId}", Ct);
        Assert.Equal(0, before!.LikesCount);

        await _authorClient.PostAsync($"/api/posts/{postId}/like", null, Ct);

        var after = await _authorClient.GetFromJsonAsync<PostDto>($"/api/posts/{postId}", Ct);
        Assert.Equal(1, after!.LikesCount);
        Assert.True(after.IsLiked);
    }

    [Fact]
    public async Task Like_on_unknown_post_returns_404()
    {
        var response = await _authorClient.PostAsync($"/api/posts/{Guid.NewGuid()}/like", null, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Like_without_cookie_returns_401()
    {
        var postId = await CreatePostAsync();

        var response = await _factory.CreateAnonymousClient().PostAsync($"/api/posts/{postId}/like", null, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private sealed record CreatedResponse(Guid Id);
}
