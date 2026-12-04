using MassTransit;
using MediaPlatform.Contracts.Search;

namespace MediaPlatform.Search.Api.Consumers;

public static class IndexingRegistration
{
    /// <summary>
    /// One queue for every indexing message, same transport rules as Media.Api: sources Send to
    /// queue:search-indexing and consume topology is off (Azure Service Bus Basic has no topics).
    /// Consumers that share an endpoint name are hosted on that single queue.
    /// Used by Program.cs and by the tests' in-memory harness, so both run the same endpoint and retry setup.
    /// </summary>
    public static void AddSearchIndexingConsumers(this IBusRegistrationConfigurator x)
    {
        x.AddConsumer<PostIndexedConsumer>(ConfigureConsumer).Endpoint(ConfigureEndpoint);
        x.AddConsumer<VideoIndexedConsumer>(ConfigureConsumer).Endpoint(ConfigureEndpoint);
        x.AddConsumer<UserIndexedConsumer>(ConfigureConsumer).Endpoint(ConfigureEndpoint);
    }

    private static void ConfigureEndpoint(IEndpointRegistrationConfigurator e)
    {
        e.Name = SearchQueues.Indexing;
        e.ConfigureConsumeTopology = false;
    }

    // Elasticsearch may be briefly unavailable (restart, GC pause): back off before the message
    // goes to search-indexing_error. Stale versions are not errors (see SearchDocumentWriter).
    private static void ConfigureConsumer<TConsumer>(IConsumerConfigurator<TConsumer> c) where TConsumer : class =>
        c.UseMessageRetry(r => r.Intervals(
            TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30)));
}
