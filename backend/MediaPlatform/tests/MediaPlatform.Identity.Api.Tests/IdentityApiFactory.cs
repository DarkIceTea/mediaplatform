using MassTransit;
using MediaPlatform.Contracts.Search;
using MediaPlatform.Identity.Api.Data;
using MediaPlatform.Tests.Common;
using Microsoft.Extensions.DependencyInjection;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace MediaPlatform.Identity.Api.Tests;

public sealed class IdentityApiFactory(PostgresFixture postgres) : ApiFactory<Program>
{
    private readonly string _connectionString = postgres.CreateDatabaseConnectionString("identity");

    protected override IEnumerable<KeyValuePair<string, string?>> Settings =>
        [new("ConnectionStrings:identitydb", _connectionString)];

    // Program.cs wires RabbitMQ from ConnectionStrings:messaging. The test harness replaces that
    // with the in-memory transport but keeps the same EF Core bus outbox, so sends still go
    // through OutboxMessage + SaveChangesAsync.
    protected override void ConfigureTestServices(IServiceCollection services) =>
        services.AddMassTransitTestHarness(x =>
        {
            x.AddEntityFrameworkOutbox<AuthDbContext>(o =>
            {
                o.UsePostgres();
                o.UseBusOutbox();
                o.QueryDelay = TimeSpan.FromMilliseconds(100);
            });

            // Stands in for Search.Api on queue:search-indexing. The outbox forwards the serialized
            // body, so harness.Sent can't match it by type; assert on harness.Consumed instead.
            x.AddConsumer<SearchIndexStub>().Endpoint(e => e.Name = SearchQueues.Indexing);
        });

    public sealed class SearchIndexStub : IConsumer<UserIndexed>
    {
        public Task Consume(ConsumeContext<UserIndexed> context) => Task.CompletedTask;
    }
}
