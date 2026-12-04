using System.Text.Json.Nodes;

namespace MediaPlatform.Search.Api.Search;

public enum SearchType { All, Posts, Videos, Users }

public enum SearchSort { Relevance, Newest }

public sealed class SearchQuery
{
    public string Q { get; init; } = string.Empty;
    public SearchType? Type { get; init; }
    public SearchSort Sort { get; init; } = SearchSort.Relevance;
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 10;
}

public sealed class SuggestQuery
{
    public string Q { get; init; } = string.Empty;
}

/// <param name="Type">post | video | user.</param>
/// <param name="Document">The indexed document as stored (camelCase fields of that type).</param>
/// <param name="Highlights">Field name → HTML-escaped fragments with matches wrapped in &lt;em&gt;.</param>
public record SearchHitDto(
    string Type,
    string Id,
    double? Score,
    JsonObject Document,
    Dictionary<string, IReadOnlyCollection<string>> Highlights);

/// <param name="CountsByType">Matches per type for the whole query, regardless of the type filter.</param>
public record SearchResultsResponse(
    List<SearchHitDto> Items,
    long TotalCount,
    int Page,
    int PageSize,
    Dictionary<string, long> CountsByType);

public record SuggestionDto(string Type, string Id, string Text);
