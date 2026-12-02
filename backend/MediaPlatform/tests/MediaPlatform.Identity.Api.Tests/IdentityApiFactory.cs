using MediaPlatform.Tests.Common;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace MediaPlatform.Identity.Api.Tests;

public sealed class IdentityApiFactory(PostgresFixture postgres) : ApiFactory<Program>
{
    private readonly string _connectionString = postgres.CreateDatabaseConnectionString("identity");

    protected override IEnumerable<KeyValuePair<string, string?>> Settings =>
        [new("ConnectionStrings:identitydb", _connectionString)];
}
