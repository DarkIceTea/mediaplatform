using System.Text.Json.Nodes;
using Elastic.Clients.Elasticsearch;
using Elastic.Transport;

namespace MediaPlatform.Search.Api.Indexing;

/// <summary>
/// Creates the physical indices and their aliases if they don't exist yet. Idempotent, so it is
/// safe to run on every start in Development and as the <c>--init-indices</c> k8s Job.
/// Mappings are sent as raw JSON (Indexing/Mappings/*.json) through the low-level transport,
/// so they read exactly like the Elasticsearch docs.
/// </summary>
public sealed class IndexInitializer(ElasticsearchClient client, ILogger<IndexInitializer> logger)
{
    public async Task EnsureIndicesAsync(CancellationToken ct = default)
    {
        foreach (var index in SearchIndices.All)
        {
            await EnsureIndexAsync(index, ct);
        }
    }

    private async Task EnsureIndexAsync(IndexDefinition index, CancellationToken ct)
    {
        var aliasCheck = await client.Transport.HeadAsync($"/_alias/{index.Alias}", ct);
        if (aliasCheck.ApiCallDetails.HttpStatusCode == 200)
        {
            logger.LogInformation("Search index alias {Alias} already exists", index.Alias);
            return;
        }

        if (aliasCheck.ApiCallDetails.HttpStatusCode != 404)
        {
            throw new InvalidOperationException(
                $"Cannot check alias {index.Alias}: {aliasCheck.ApiCallDetails.DebugInformation}");
        }

        // The alias is created together with the index, so there is never an index without it.
        var body = JsonNode.Parse(await ReadMappingAsync(index.MappingResource, ct))!.AsObject();
        body["aliases"] = new JsonObject
        {
            [index.Alias] = new JsonObject { ["is_write_index"] = true }
        };

        var response = await client.Transport.PutAsync<StringResponse>(
            $"/{index.PhysicalName}", PostData.String(body.ToJsonString()), ct);

        if (response.ApiCallDetails.HasSuccessfulStatusCode)
        {
            logger.LogInformation("Created search index {Index} with alias {Alias}", index.PhysicalName, index.Alias);
            return;
        }

        // Another replica won the race: that's fine.
        if (response.Body?.Contains("resource_already_exists_exception") == true)
        {
            logger.LogInformation("Search index {Index} was created concurrently", index.PhysicalName);
            return;
        }

        throw new InvalidOperationException(
            $"Failed to create index {index.PhysicalName}: {response.ApiCallDetails.HttpStatusCode} {response.Body}");
    }

    private static async Task<string> ReadMappingAsync(string resource, CancellationToken ct)
    {
        var assembly = typeof(IndexInitializer).Assembly;
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith($".Mappings.{resource}"));
        await using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(ct);
    }
}
