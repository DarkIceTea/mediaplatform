using System.Text.Json.Nodes;
using Elastic.Clients.Elasticsearch;
using Elastic.Transport;
using MediaPlatform.Search.Api.Indexing;
using Microsoft.Extensions.DependencyInjection;

namespace MediaPlatform.Search.Api.Tests;

public class IndexInitializerTests(SearchApiFactory factory) : IClassFixture<SearchApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Aliases => new(SearchIndices.All.Select(i => i.Alias));

    [Theory]
    [MemberData(nameof(Aliases))]
    public async Task Startup_creates_each_versioned_index_behind_its_alias(string alias)
    {
        var index = SearchIndices.All.Single(i => i.Alias == alias);

        var response = await factory.Elastic.Transport.GetAsync<StringResponse>($"/_alias/{alias}", Ct);

        Assert.Equal(200, response.ApiCallDetails.HttpStatusCode);
        var body = JsonNode.Parse(response.Body)!.AsObject();
        var physical = Assert.Single(body);
        Assert.Equal(index.PhysicalName, physical.Key);
        Assert.True(physical.Value!["aliases"]![alias]!["is_write_index"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Running_init_again_is_idempotent_even_concurrently()
    {
        var initializer = factory.Services.GetRequiredService<IndexInitializer>();

        // Like several pods starting at once or the k8s Job re-running.
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => initializer.EnsureIndicesAsync(Ct)));

        var response = await factory.Elastic.Transport.GetAsync<StringResponse>("/_alias/posts", Ct);
        Assert.Single(JsonNode.Parse(response.Body)!.AsObject());
    }

    [Fact]
    public async Task Mappings_are_strict_so_unknown_fields_are_rejected()
    {
        var id = Guid.NewGuid();

        var response = await factory.Elastic.IndexAsync(
            new { type = DocumentTypes.Post, id, title = "T", email = "leak@example.com" },
            i => i.Index(SearchIndices.Posts.Alias).Id(id.ToString()), Ct);

        Assert.False(response.IsValidResponse);
        Assert.Equal(400, response.ApiCallDetails.HttpStatusCode);
        Assert.Contains("strict_dynamic_mapping_exception", response.DebugInformation);
    }
}
