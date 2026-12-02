using System.Net;
using System.Net.Http.Json;
using MediaPlatform.Chat.Api.Controllers;
using MediaPlatform.Chat.Api.Hubs;
using MediaPlatform.Tests.Common;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace MediaPlatform.Chat.Api.Tests;

public class ChatEndpointsTests(ChatApiFactory factory) : IClassFixture<ChatApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Rest_endpoints_require_the_jwt_cookie()
    {
        var client = factory.CreateAnonymousClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/chats/users", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"/api/chats/{Guid.NewGuid()}/messages", Ct)).StatusCode);
    }

    [Fact]
    public async Task Users_comes_from_identity_api_without_the_current_user()
    {
        var me = TestUser.Create("me");
        var other = TestUser.Create("other");
        factory.IdentityUsers.Clear();
        factory.IdentityUsers.AddRange([
            new ChatUserDto(me.Id, me.UserName, me.DisplayName),
            new ChatUserDto(other.Id, other.UserName, other.DisplayName)
        ]);

        var users = await factory.CreateClientFor(me).GetFromJsonAsync<List<ChatUserDto>>("/api/chats/users", Ct);

        Assert.Equal([other.Id], users!.Select(u => u.Id));
        // Resolved through service discovery name, like in AppHost / k8s.
        Assert.Contains(factory.IdentityRequests, u => u.Host == "identity-api" && u.AbsolutePath == "/api/auth/users");
    }

    [Fact]
    public async Task Hub_delivers_message_to_receiver_echoes_to_sender_and_persists_it()
    {
        var alice = TestUser.Create("alice");
        var bob = TestUser.Create("bob");

        await using var aliceHub = factory.CreateHubConnection(alice);
        await using var bobHub = factory.CreateHubConnection(bob);
        var received = new TaskCompletionSource<ChatMessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sent = new TaskCompletionSource<ChatMessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        bobHub.On<ChatMessageDto>("ReceiveMessage", m => received.TrySetResult(m));
        aliceHub.On<ChatMessageDto>("MessageSent", m => sent.TrySetResult(m));
        await aliceHub.StartAsync(Ct);
        await bobHub.StartAsync(Ct);

        await aliceHub.InvokeAsync("SendMessage", bob.Id, "  Hello Bob  ", Ct);

        var atBob = await received.Task.WaitAsync(Timeout, Ct);
        var atAlice = await sent.Task.WaitAsync(Timeout, Ct);
        Assert.Equal(atBob, atAlice);
        Assert.Equal("Hello Bob", atBob.Content);
        Assert.Equal(alice.Id, atBob.SenderId);
        Assert.Equal(alice.DisplayName, atBob.SenderName);
        Assert.Equal(bob.Id, atBob.ReceiverId);

        // History is visible to both participants.
        var bobsHistory = await factory.CreateClientFor(bob).GetFromJsonAsync<List<ChatMessageDto>>($"/api/chats/{alice.Id}/messages", Ct);
        Assert.Equal([atBob.Id], bobsHistory!.Select(m => m.Id));
    }

    [Fact]
    public async Task History_contains_both_directions_in_order_and_nothing_from_other_conversations()
    {
        var alice = TestUser.Create("alice");
        var bob = TestUser.Create("bob");
        var carol = TestUser.Create("carol");
        await using var aliceHub = factory.CreateHubConnection(alice);
        await using var bobHub = factory.CreateHubConnection(bob);
        await aliceHub.StartAsync(Ct);
        await bobHub.StartAsync(Ct);

        await aliceHub.InvokeAsync("SendMessage", bob.Id, "1", Ct);
        await bobHub.InvokeAsync("SendMessage", alice.Id, "2", Ct);
        await aliceHub.InvokeAsync("SendMessage", carol.Id, "not for bob", Ct);
        await aliceHub.InvokeAsync("SendMessage", bob.Id, "3", Ct);

        var history = await factory.CreateClientFor(alice).GetFromJsonAsync<List<ChatMessageDto>>($"/api/chats/{bob.Id}/messages", Ct);

        Assert.Equal(["1", "2", "3"], history!.Select(m => m.Content));
    }

    [Theory]
    [InlineData("self", "Hi", "yourself")]
    [InlineData("other", "", "must not be empty")]
    public async Task Invalid_message_is_rejected_with_a_readable_HubException(string receiver, string content, string expected)
    {
        var alice = TestUser.Create("alice");
        await using var hub = factory.CreateHubConnection(alice);
        await hub.StartAsync(Ct);

        var receiverId = receiver == "self" ? alice.Id : Guid.NewGuid();
        var ex = await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync("SendMessage", receiverId, content, Ct));

        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public async Task Hub_rejects_connections_without_the_cookie()
    {
        await using var hub = factory.CreateHubConnection(user: null);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => hub.StartAsync(Ct));

        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
    }
}
