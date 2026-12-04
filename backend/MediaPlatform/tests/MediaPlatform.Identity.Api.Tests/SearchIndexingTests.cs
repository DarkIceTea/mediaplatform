using System.Net;
using System.Net.Http.Json;
using MassTransit.Testing;
using MediaPlatform.Contracts.Search;
using MediaPlatform.Tests.Common;
using MediaPlatform.Identity.Api.Controllers;

namespace MediaPlatform.Identity.Api.Tests;

/// <summary>
/// Register sends UserIndexed through the EF Core bus outbox; UserManager.CreateAsync saves it with the user.
/// </summary>
public class SearchIndexingTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Resolve before the first request: the harness only records messages from the moment it is
    // created, and the outbox may deliver before a lazily resolved harness exists.
    private readonly ITestHarness _harness = factory.Services.GetTestHarness();

    private static RegisterRequest NewUser()
    {
        var id = Guid.NewGuid().ToString("N")[..10];
        return new RegisterRequest($"user_{id}", $"{id}@example.com", $"User {id}", "secret1");
    }

    [Fact]
    public async Task Register_sends_the_public_profile_to_the_search_queue()
    {
        var request = NewUser();

        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/register", request, Ct);
        response.EnsureSuccessStatusCode();

        Assert.True(await Eventually.TrueAsync(() => _harness.Consumed.Select<UserIndexed>(m => m.Context.Message.UserName == request.UserName).Any(), Ct));
        var sent = _harness.Consumed.Select<UserIndexed>(m => m.Context.Message.UserName == request.UserName).Single().Context;

        Assert.Equal(SearchQueues.Indexing, sent.DestinationAddress!.AbsolutePath.Trim('/'));
        Assert.Equal(request.DisplayName, sent.Message.DisplayName);
        Assert.NotEqual(Guid.Empty, sent.Message.Id);
    }

    [Fact]
    public async Task Failed_registration_does_not_send_UserIndexed()
    {
        var first = NewUser();
        (await factory.CreateClient().PostAsJsonAsync("/api/auth/register", first, Ct)).EnsureSuccessStatusCode();

        // Same user name, new email: passes the email check, then UserManager rejects it, so the
        // pending outbox message must be discarded together with the user.
        var duplicate = NewUser() with { UserName = first.UserName };
        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/register", duplicate, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        Assert.True(await Eventually.TrueAsync(() => _harness.Consumed.Select<UserIndexed>(m => m.Context.Message.UserName == first.UserName).Any(), Ct));
        await Task.Delay(TimeSpan.FromSeconds(1), Ct); // several outbox polls (QueryDelay = 100 ms)
        Assert.Single(_harness.Consumed.Select<UserIndexed>(m => m.Context.Message.UserName == first.UserName));
    }
}
