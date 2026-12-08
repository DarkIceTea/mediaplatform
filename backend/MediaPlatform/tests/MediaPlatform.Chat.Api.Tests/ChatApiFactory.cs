using System.Net;
using System.Net.Http.Json;
using MediaPlatform.Chat.Api.Controllers;
using MediaPlatform.Tests.Common;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

#pragma warning disable xUnit3005
[assembly: AssemblyFixture(typeof(PostgresFixture))]
#pragma warning restore xUnit3005

namespace MediaPlatform.Chat.Api.Tests;

/// <summary>
/// Chat.Api with a real Postgres database, no Redis (Program.cs skips the backplane without a
/// connection string) and Identity.Api replaced by a fake HTTP handler.
/// </summary>
public sealed class ChatApiFactory(PostgresFixture postgres) : ApiFactory<Program>
{
    private readonly string _connectionString = postgres.CreateDatabaseConnectionString("chat");

    /// <summary>Users that the fake <c>GET /api/auth/users</c> returns.</summary>
    public List<ChatUserDto> IdentityUsers { get; } = [];

    public List<Uri> IdentityRequests { get; } = [];

    protected override IEnumerable<KeyValuePair<string, string?>> Settings =>
        [new("ConnectionStrings:chatdb", _connectionString)];

    protected override void ConfigureTestServices(IServiceCollection services) =>
        services.AddHttpClient("identity-service")
            .ConfigurePrimaryHttpMessageHandler(() => new FakeIdentityHandler(this));

    /// <summary>SignalR client for <paramref name="user"/>, authenticated with the jwt cookie.</summary>
    public HubConnection CreateHubConnection(TestUser? user)
    {
        return new HubConnectionBuilder()
            .WithUrl(new Uri(Server.BaseAddress, "/hubs/chat"), options =>
            {
                // TestServer has no real sockets; long polling goes through its in-memory handler.
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => Server.CreateHandler();
                if (user is not null)
                    options.Headers["Cookie"] = $"{TestJwt.CookieName}={TestJwt.CreateToken(user)}";
            })
            .Build();
    }

    private sealed class FakeIdentityHandler(ChatApiFactory factory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (factory.IdentityRequests) factory.IdentityRequests.Add(request.RequestUri!);

            var response = request.RequestUri!.AbsolutePath == "/api/auth/users"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(factory.IdentityUsers) }
                : new HttpResponseMessage(HttpStatusCode.NotFound);
            return Task.FromResult(response);
        }
    }
}
