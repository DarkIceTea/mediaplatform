using MediaPlatform.Search.Api.Search;
using Microsoft.AspNetCore.Mvc;

namespace MediaPlatform.Search.Api.Controllers;

/// <summary>
/// Read-only search over public content. Anonymous on purpose: everything in the index
/// (posts, Ready videos, public profile fields) is already visible to anonymous users.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class SearchController(SearchService searchService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SearchResultsResponse>> Search([FromQuery] SearchQuery query, CancellationToken ct)
        => Ok(await searchService.SearchAsync(query, ct));

    [HttpGet("suggest")]
    public async Task<ActionResult<List<SuggestionDto>>> Suggest([FromQuery] SuggestQuery query, CancellationToken ct)
        => Ok(await searchService.SuggestAsync(query, ct));
}
