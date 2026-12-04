using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using MediaPlatform.Search.Api.Search;
using MediaPlatform.Tests.Common;

namespace MediaPlatform.Search.Api.Tests;

/// <summary>
/// HTTP tests against real Elasticsearch. Each test seeds its own documents tagged with a unique token,
/// so counts and ordering only ever involve that test's documents.
/// </summary>
public class SearchEndpointsTests(SearchApiFactory factory) : IClassFixture<SearchApiFactory>
{
    private readonly string _token = TestData.NewToken();
    private readonly HttpClient _client = factory.CreateAnonymousClient(); // search is public
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<SearchResults> SearchAsync(string query)
    {
        var response = await _client.GetAsync($"/api/search?{query}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadJsonAsync<SearchResults>();
    }

    [Fact]
    public async Task Search_matches_every_type_and_counts_them()
    {
        await factory.SeedAsync(
            TestData.Post($"About {_token}"),
            TestData.Post("Other title", content: $"mentions {_token} in the body"),
            TestData.Video("Clip", description: $"{_token} video"),
            TestData.User("Dana", bio: $"I like {_token}"));

        var result = await SearchAsync($"q={_token}");

        Assert.Equal(4, result.TotalCount);
        Assert.Equal(new Dictionary<string, long> { ["post"] = 2, ["video"] = 1, ["user"] = 1 }, result.CountsByType);
        Assert.Equal(["post", "post", "user", "video"], result.Items.Select(i => i.Type).Order());
        Assert.All(result.Items, i => Assert.Equal(i.Type, i.Document["type"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Type_filter_narrows_items_but_keeps_the_tab_counters()
    {
        var video = TestData.Video($"{_token} clip");
        await factory.SeedAsync(TestData.Post($"{_token} one"), TestData.Post($"{_token} two"), video);

        var result = await SearchAsync($"q={_token}&type=videos");

        var item = Assert.Single(result.Items);
        Assert.Equal(video.Id.ToString(), item.Id);
        Assert.Equal(1, result.TotalCount);
        // Counters come from the aggregation, which ignores post_filter.
        Assert.Equal(2, result.CountsByType["post"]);
        Assert.Equal(1, result.CountsByType["video"]);
        Assert.Equal(0, result.CountsByType["user"]);
    }

    [Fact]
    public async Task Title_matches_rank_above_content_matches()
    {
        var inContent = TestData.Post("Something else", content: $"{_token} deep in the text");
        var inTitle = TestData.Post($"{_token} headline");
        await factory.SeedAsync(inContent, inTitle);

        var result = await SearchAsync($"q={_token}");

        Assert.Equal([inTitle.Id.ToString(), inContent.Id.ToString()], result.Items.Select(i => i.Id));
    }

    [Theory]
    [InlineData("Программирование на C#", "программированию")]   // russian stemmer
    [InlineData("Running marathons", "runs")]                      // english stemmer
    public async Task Morphological_forms_match_through_the_language_subfields(string title, string query)
    {
        var post = TestData.Post($"{title} {_token}");
        await factory.SeedAsync(post);

        var result = await SearchAsync($"q={Uri.EscapeDataString(query)}&pageSize=50");

        Assert.Contains(result.Items, i => i.Id == post.Id.ToString());
    }

    [Fact]
    public async Task Typos_are_tolerated()
    {
        var post = TestData.Post($"Guide {_token}");
        await factory.SeedAsync(post);
        var typo = _token[..^1] + (_token[^1] == 'x' ? 'y' : 'x');

        var result = await SearchAsync($"q={typo}");

        Assert.Equal(post.Id.ToString(), Assert.Single(result.Items).Id);
    }

    [Fact]
    public async Task Highlights_escape_user_html_and_mark_matches()
    {
        await factory.SeedAsync(TestData.Post("Title", content: $"<script>alert(1)</script> {_token}"));

        var result = await SearchAsync($"q={_token}");

        var fragment = Assert.Single(Assert.Single(result.Items).Highlights["content"]);
        Assert.Contains($"<em>{_token}</em>", fragment);
        Assert.Contains("&lt;script&gt;", fragment);
        Assert.DoesNotContain("<script>", fragment);
    }

    [Fact]
    public async Task Newest_sort_orders_by_creation_date()
    {
        var old = TestData.Post($"{_token} {_token} {_token}", createdAt: DateTime.UtcNow.AddDays(-2)); // more relevant
        var recent = TestData.Post($"{_token} recent", createdAt: DateTime.UtcNow.AddHours(-1));
        await factory.SeedAsync(old, recent);

        var result = await SearchAsync($"q={_token}&sort=newest");

        Assert.Equal([recent.Id.ToString(), old.Id.ToString()], result.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task Results_are_paged()
    {
        var now = DateTime.UtcNow;
        var posts = Enumerable.Range(0, 3).Select(n => TestData.Post($"{_token} {n}", createdAt: now.AddMinutes(-n))).ToArray();
        await factory.SeedAsync(posts);

        var page2 = await SearchAsync($"q={_token}&sort=newest&page=2&pageSize=2");

        Assert.Equal(3, page2.TotalCount);
        Assert.Equal(2, page2.Page);
        Assert.Equal(2, page2.PageSize);
        Assert.Equal(posts[2].Id.ToString(), Assert.Single(page2.Items).Id);
    }

    [Fact]
    public async Task Suggest_completes_a_prefix_of_titles_and_names()
    {
        var post = TestData.Post($"Learning {_token}");
        var user = TestData.User($"{_token} Smith");
        await factory.SeedAsync(post, user, TestData.Post("Unrelated"));

        var response = await _client.GetAsync($"/api/search/suggest?q={_token[..9]}", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var suggestions = await response.ReadJsonAsync<List<SuggestionDto>>();
        Assert.Equivalent(new[]
        {
            new SuggestionDto("post", post.Id.ToString(), $"Learning {_token}"),
            new SuggestionDto("user", user.Id.ToString(), $"{_token} Smith"),
        }, suggestions, strict: true);
    }

    [Theory]
    [InlineData("/api/search?q=a", "q")]
    [InlineData("/api/search?q=ab&page=101", "page")]
    [InlineData("/api/search?q=ab&pageSize=51", "pageSize")]
    [InlineData("/api/search/suggest?q=", "q")]
    public async Task Invalid_queries_return_camelCase_validation_errors(string url, string field)
    {
        var response = await _client.GetAsync(url, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(field, (await response.ReadValidationErrorsAsync()).Keys);
    }

    [Fact]
    public async Task Unknown_type_returns_400()
    {
        var response = await _client.GetAsync("/api/search?q=ab&type=comments", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private sealed record SearchResults(
        List<Hit> Items, long TotalCount, int Page, int PageSize, Dictionary<string, long> CountsByType);

    private sealed record Hit(string Type, string Id, double? Score, JsonObject Document, Dictionary<string, string[]> Highlights);
}
