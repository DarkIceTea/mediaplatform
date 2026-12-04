using Elastic.Clients.Elasticsearch;

namespace MediaPlatform.Search.Api.Indexing;

/// <summary>
/// Upserts a whole document using the event time as an external version.
/// Elasticsearch rejects a write whose version is not greater than the stored one (409),
/// so a late or redelivered message can never overwrite a newer document.
/// </summary>
public sealed class SearchDocumentWriter(ElasticsearchClient client, ILogger<SearchDocumentWriter> logger)
{
    public async Task UpsertAsync<TDocument>(
        IndexDefinition index, Guid id, TDocument document, DateTime occurredAt, CancellationToken ct)
    {
        var response = await client.IndexAsync(document, i => i
            .Index(index.Alias)
            .Id(id.ToString())
            .Version(occurredAt.Ticks)
            .VersionType(VersionType.External), ct);

        if (response.IsValidResponse)
        {
            logger.LogDebug("Indexed {Type} {Id}", index.DocumentType, id);
            return;
        }

        if (response.ApiCallDetails.HttpStatusCode == 409)
        {
            logger.LogInformation("Skipped stale {Type} {Id} (a newer version is already indexed)", index.DocumentType, id);
            return;
        }

        // Throw so MassTransit retries; after the last retry the message goes to search-indexing_error.
        throw new InvalidOperationException(
            $"Failed to index {index.DocumentType} {id}: {response.DebugInformation}");
    }
}
