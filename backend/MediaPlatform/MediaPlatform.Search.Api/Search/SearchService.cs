using System.Text.Json.Nodes;
using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.Aggregations;
using Elastic.Clients.Elasticsearch.Core.Search;
using Elastic.Clients.Elasticsearch.QueryDsl;
using Elastic.Transport.Products.Elasticsearch;
using MediaPlatform.Search.Api.Indexing;

namespace MediaPlatform.Search.Api.Search;

public sealed class SearchService(ElasticsearchClient client)
{
    private const string TypeAggregation = "by_type";

    // Every text field is searched three ways: as-is (standard), with Russian and with English
    // stemming. most_fields adds the scores, so a document matching in several ways ranks higher.
    private static readonly string[] SearchFields =
    [
        "title^3", "title.ru^3", "title.en^3",
        "content", "content.ru", "content.en",
        "description", "description.ru", "description.en",
        "displayName^3", "userName^2",
        "bio", "bio.ru", "bio.en",
        "authorDisplayName", "authorName",
    ];

    private static readonly string[] HighlightFields =
        ["title", "title.ru", "content", "content.ru", "description", "description.ru", "displayName", "userName", "bio", "bio.ru"];

    private static readonly string[] SuggestFields =
    [
        "title.suggest", "title.suggest._2gram", "title.suggest._3gram",
        "displayName.suggest", "displayName.suggest._2gram", "displayName.suggest._3gram",
        "userName.suggest", "userName.suggest._2gram", "userName.suggest._3gram",
    ];

    private static Indices AllIndices => Indices.Parse(string.Join(',', SearchIndices.All.Select(i => i.Alias)));

    public async Task<SearchResultsResponse> SearchAsync(SearchQuery query, CancellationToken ct)
    {
        var request = new SearchRequest(AllIndices)
        {
            From = (query.Page - 1) * query.PageSize,
            Size = query.PageSize,
            TrackTotalHits = new TrackHits(true),
            Query = new MultiMatchQuery
            {
                Query = query.Q,
                Fields = Fields.FromStrings(SearchFields),
                Type = TextQueryType.MostFields,
                Fuzziness = new Fuzziness("AUTO"),
            },
            // The aggregation sees all matches; post_filter narrows only the returned hits.
            // That's how the "Posts (12) / Videos (3) / People (1)" tab counters stay correct
            // while one tab is selected.
            PostFilter = query.Type is null or SearchType.All
                ? (Query?)null
                : new TermQuery { Field = "type", Value = ToDocumentType(query.Type.Value) },
            Aggregations = new Dictionary<string, Aggregation>
            {
                [TypeAggregation] = new TermsAggregation { Field = new Field("type"), Size = DocumentTypes.All.Count },
            },
            Highlight = new Highlight
            {
                // Escape user content first, then add the tags: the frontend can render it as HTML safely.
                Encoder = HighlighterEncoder.Html,
                PreTags = ["<em>"],
                PostTags = ["</em>"],
                RequireFieldMatch = false,
                Fields = HighlightFields.ToDictionary(
                    f => new Field(f),
                    _ => new HighlightField { FragmentSize = 150, NumberOfFragments = 2 }),
            },
            Sort = query.Sort == SearchSort.Newest
                ? [new SortOptions { Field = new FieldSort { Field = "createdAt", Order = SortOrder.Desc } }]
                : null,
        };

        var response = await client.SearchAsync<JsonObject>(request, ct);
        EnsureValid(response);

        var counts = DocumentTypes.All.ToDictionary(t => t, _ => 0L);
        if (response.Aggregations?.GetStringTerms(TypeAggregation) is { } terms)
        {
            foreach (var bucket in terms.Buckets)
            {
                if (bucket.Key.TryGetString(out var type)) counts[type] = bucket.DocCount;
            }
        }

        var items = response.Hits.Select(hit => new SearchHitDto(
            Type: hit.Source?["type"]?.GetValue<string>() ?? "unknown",
            Id: hit.Id!,
            Score: hit.Score,
            Document: hit.Source ?? new JsonObject(),
            Highlights: MergeHighlights(hit.Highlight))).ToList();

        return new SearchResultsResponse(items, response.Total,
            query.Page, query.PageSize, counts);
    }

    public async Task<List<SuggestionDto>> SuggestAsync(SuggestQuery query, CancellationToken ct)
    {
        var request = new SearchRequest(AllIndices)
        {
            Size = 5,
            Query = new MultiMatchQuery
            {
                Query = query.Q,
                Fields = Fields.FromStrings(SuggestFields),
                Type = TextQueryType.BoolPrefix,
            },
            Source = new SourceConfig(new SourceFilter { Includes = Fields.FromStrings(["type", "title", "displayName", "userName"]) }),
        };

        var response = await client.SearchAsync<JsonObject>(request, ct);
        EnsureValid(response);

        return response.Hits
            .Where(h => h.Source is not null)
            .Select(h => new SuggestionDto(
                Type: h.Source!["type"]?.GetValue<string>() ?? "unknown",
                Id: h.Id!,
                Text: (h.Source["title"] ?? h.Source["displayName"] ?? h.Source["userName"])?.GetValue<string>() ?? string.Empty))
            .ToList();
    }

    /// <summary>Folds subfield highlights (title.ru) into the base field (title), base field first.</summary>
    private static Dictionary<string, IReadOnlyCollection<string>> MergeHighlights(
        IReadOnlyDictionary<string, IReadOnlyCollection<string>>? highlight)
    {
        var result = new Dictionary<string, IReadOnlyCollection<string>>();
        if (highlight is null) return result;

        foreach (var (field, fragments) in highlight.OrderBy(h => h.Key.Contains('.')))
        {
            var baseField = field.Split('.')[0];
            result.TryAdd(baseField, fragments);
        }

        return result;
    }

    private static string ToDocumentType(SearchType type) => type switch
    {
        SearchType.Posts => DocumentTypes.Post,
        SearchType.Videos => DocumentTypes.Video,
        SearchType.Users => DocumentTypes.User,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    private static void EnsureValid(ElasticsearchResponse response)
    {
        if (!response.IsValidResponse)
        {
            throw new InvalidOperationException($"Elasticsearch query failed: {response.DebugInformation}");
        }
    }
}
