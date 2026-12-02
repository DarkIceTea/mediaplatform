using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using MediaPlatform.Identity.Api.Entities;
using MediaPlatform.Identity.Api.Services;
using MediaPlatform.Tests.Common;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace MediaPlatform.Identity.Api.Tests;

public class JwtTokenServiceTests
{
    private readonly JwtTokenService _service = new(
        new ConfigurationBuilder().AddInMemoryCollection(TestJwt.Settings).Build());

    private readonly User _user = new()
    {
        Id = Guid.NewGuid(),
        UserName = "john_doe",
        Email = "john@example.com",
        DisplayName = "John Doe"
    };

    [Fact]
    public void Token_contains_the_claims_other_services_rely_on()
    {
        var token = new JwtSecurityTokenHandler().ReadJwtToken(_service.GenerateToken(_user));

        Assert.Equal(_user.Id.ToString(), token.Claims.Single(c => c.Type == ClaimTypes.NameIdentifier).Value);
        Assert.Equal("john_doe", token.Claims.Single(c => c.Type == ClaimTypes.Name).Value);
        Assert.Equal("john@example.com", token.Claims.Single(c => c.Type == ClaimTypes.Email).Value);
        Assert.Equal("John Doe", token.Claims.Single(c => c.Type == "displayName").Value);
        Assert.Equal(TestJwt.Issuer, token.Issuer);
        Assert.Contains(TestJwt.Audience, token.Audiences);
    }

    [Fact]
    public void Token_expires_after_configured_minutes()
    {
        var token = new JwtSecurityTokenHandler().ReadJwtToken(_service.GenerateToken(_user));

        Assert.InRange(token.ValidTo, DateTime.UtcNow.AddMinutes(59), DateTime.UtcNow.AddMinutes(61));
    }

    [Fact]
    public async Task Token_validates_with_the_shared_secret_and_not_with_another()
    {
        var jwt = _service.GenerateToken(_user);
        var handler = new JwtSecurityTokenHandler();

        TokenValidationParameters Parameters(string secret) => new()
        {
            ValidIssuer = TestJwt.Issuer,
            ValidAudience = TestJwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret))
        };

        var ok = await handler.ValidateTokenAsync(jwt, Parameters(TestJwt.Secret));
        var wrong = await handler.ValidateTokenAsync(jwt, Parameters(new string('x', 64)));

        Assert.True(ok.IsValid);
        Assert.False(wrong.IsValid);
    }
}
