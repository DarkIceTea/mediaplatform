using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace MediaPlatform.Search.Api.Tests;

/// <summary>
/// One Elasticsearch container per test assembly, configured like k8s/elasticsearch: same image,
/// single node, security on (user <c>elastic</c>), HTTP TLS off, no mmap (so no vm.max_map_count tuning).
/// </summary>
public sealed class ElasticsearchFixture : IAsyncLifetime
{
    private const string Password = "integration-tests";
    private const int HttpPort = 9200;

    private readonly IContainer _container = new ContainerBuilder("docker.elastic.co/elasticsearch/elasticsearch:8.19.4")
        .WithEnvironment("discovery.type", "single-node")
        .WithEnvironment("xpack.security.enabled", "true")
        .WithEnvironment("xpack.security.http.ssl.enabled", "false")
        .WithEnvironment("node.store.allow_mmap", "false")
        .WithEnvironment("ES_JAVA_OPTS", "-Xms512m -Xmx512m")
        .WithEnvironment("ELASTIC_PASSWORD", Password)
        .WithPortBinding(HttpPort, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r
            .ForPort(HttpPort)
            .ForPath("/_cluster/health?wait_for_status=yellow")
            .WithBasicAuthentication("elastic", Password)))
        .Build();

    public ValueTask InitializeAsync() => new(_container.StartAsync());

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    /// <summary>Same shape as the k8s secret: <c>http://elastic:&lt;pw&gt;@host:port</c>.</summary>
    public string ConnectionString =>
        $"http://elastic:{Password}@{_container.Hostname}:{_container.GetMappedPublicPort(HttpPort)}";
}
