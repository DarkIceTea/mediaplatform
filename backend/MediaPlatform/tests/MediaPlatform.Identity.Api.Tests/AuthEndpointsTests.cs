using System.Net;
using System.Net.Http.Json;
using MediaPlatform.Identity.Api.Controllers;
using MediaPlatform.Tests.Common;

namespace MediaPlatform.Identity.Api.Tests;

public class AuthEndpointsTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private readonly IdentityApiFactory _factory = factory;

    private static RegisterRequest NewUser(string password = "secret1")
    {
        var id = Guid.NewGuid().ToString("N")[..10];
        return new RegisterRequest($"user_{id}", $"{id}@example.com", $"User {id}", password);
    }

    [Fact]
    public async Task Register_sets_an_HttpOnly_jwt_cookie_and_me_returns_the_user()
    {
        var client = _factory.CreateClient(); // keeps cookies, like a browser
        var request = NewUser();

        var register = await client.PostAsJsonAsync("/api/auth/register", request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, register.StatusCode);
        var setCookie = Assert.Single(register.Headers.GetValues("Set-Cookie"), h => h.StartsWith("jwt="));
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);

        var body = await register.ReadJsonAsync<AuthResponse>();
        Assert.Equal(new AuthResponse(request.UserName, request.Email, request.DisplayName), body);

        var me = await client.GetAsync("/api/auth/me", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var meBody = await me.ReadJsonAsync<MeResponse>();
        Assert.Equal(request.Email, meBody.Email);
        Assert.Equal(request.DisplayName, meBody.DisplayName);
    }

    [Fact]
    public async Task Me_without_cookie_returns_401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/auth/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_with_token_signed_by_another_key_returns_401()
    {
        var client = _factory.CreateAnonymousClient();
        client.DefaultRequestHeaders.Add("Cookie", $"jwt={TestJwt.CreateToken(TestUser.Create(), secret: new string('k', 64))}");

        var response = await client.GetAsync("/api/auth/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_with_expired_token_returns_401()
    {
        var client = _factory.CreateAnonymousClient();
        client.DefaultRequestHeaders.Add("Cookie", $"jwt={TestJwt.CreateToken(TestUser.Create(), expires: DateTime.UtcNow.AddMinutes(-10))}");

        var response = await client.GetAsync("/api/auth/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Register_with_existing_email_returns_400()
    {
        var client = _factory.CreateAnonymousClient();
        var request = NewUser();
        await client.PostAsJsonAsync("/api/auth/register", request, TestContext.Current.CancellationToken);

        var duplicate = await client.PostAsJsonAsync("/api/auth/register",
            request with { UserName = request.UserName + "_2" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
    }

    [Fact]
    public async Task Register_with_taken_user_name_maps_identity_error_to_userName_field()
    {
        var client = _factory.CreateAnonymousClient();
        var first = NewUser();
        await client.PostAsJsonAsync("/api/auth/register", first, TestContext.Current.CancellationToken);

        var second = NewUser() with { UserName = first.UserName };
        var response = await client.PostAsJsonAsync("/api/auth/register", second, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("userName", (await response.ReadValidationErrorsAsync()).Keys);
    }

    [Fact]
    public async Task Register_with_invalid_body_returns_validation_problem_with_camelCase_keys()
    {
        var response = await _factory.CreateAnonymousClient().PostAsJsonAsync("/api/auth/register",
            new { userName = "", email = "bad", displayName = "", password = "1" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var errors = await response.ReadValidationErrorsAsync();
        Assert.Equivalent(new[] { "userName", "email", "displayName", "password" }, errors.Keys, strict: true);
    }

    [Fact]
    public async Task Login_with_correct_password_sets_cookie()
    {
        var client = _factory.CreateAnonymousClient();
        var user = NewUser();
        await client.PostAsJsonAsync("/api/auth/register", user, TestContext.Current.CancellationToken);

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(user.Email, user.Password), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), h => h.StartsWith("jwt="));
    }

    [Theory]
    [InlineData("wrong-password")]
    [InlineData(null)] // unknown email
    public async Task Login_with_bad_credentials_returns_401(string? password)
    {
        var client = _factory.CreateAnonymousClient();
        var user = NewUser();
        await client.PostAsJsonAsync("/api/auth/register", user, TestContext.Current.CancellationToken);

        var login = password is null
            ? new LoginRequest("nobody@example.com", user.Password)
            : new LoginRequest(user.Email, password);
        var response = await client.PostAsJsonAsync("/api/auth/login", login, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logout_expires_the_cookie()
    {
        var client = _factory.CreateClient();
        await client.PostAsJsonAsync("/api/auth/register", NewUser(), TestContext.Current.CancellationToken);

        var logout = await client.PostAsync("/api/auth/logout", null, TestContext.Current.CancellationToken);
        var me = await client.GetAsync("/api/auth/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task Users_is_anonymous_and_does_not_expose_emails()
    {
        // Chat.Api calls this endpoint server-to-server without a cookie.
        var client = _factory.CreateAnonymousClient();
        var user = NewUser();
        await client.PostAsJsonAsync("/api/auth/register", user, TestContext.Current.CancellationToken);

        var response = await client.GetAsync("/api/auth/users", TestContext.Current.CancellationToken);
        var json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(user.UserName, json);
        Assert.DoesNotContain(user.Email, json);
    }

    private sealed record MeResponse(Guid Id, string UserName, string Email, string DisplayName, DateTime CreatedAt);
}
