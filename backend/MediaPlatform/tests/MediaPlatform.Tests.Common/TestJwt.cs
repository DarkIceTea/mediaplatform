using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace MediaPlatform.Tests.Common;

/// <summary>
/// JWT settings shared by every service under test, and a token factory that produces the same
/// claims as Identity.Api's JwtTokenService (NameIdentifier, Name, Email, displayName).
/// </summary>
public static class TestJwt
{
    public const string Secret = "integration_tests_secret_key_that_is_long_enough_for_hs256!";
    public const string Issuer = "MediaPlatformTests";
    public const string Audience = "MediaPlatformTestsClient";
    public const string CookieName = "jwt";

    public static string CreateToken(TestUser user, string? secret = null, DateTime? expires = null)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret ?? Secret));
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.UserName),
            new Claim(ClaimTypes.Email, $"{user.UserName}@test.local"),
            new Claim("displayName", user.DisplayName),
        };

        var token = new JwtSecurityToken(
            Issuer,
            Audience,
            claims,
            notBefore: expires is { } e && e < DateTime.UtcNow ? e.AddHours(-1) : null,
            expires: expires ?? DateTime.UtcNow.AddMinutes(30),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    /// <summary>Settings to pass to the host: what AppHost injects as JwtSettings__* env vars.</summary>
    public static IEnumerable<KeyValuePair<string, string?>> Settings =>
    [
        new("JwtSettings:Secret", Secret),
        new("JwtSettings:Issuer", Issuer),
        new("JwtSettings:Audience", Audience),
        new("JwtSettings:ExpiryInMinutes", "60"),
    ];
}

public sealed record TestUser(Guid Id, string UserName, string DisplayName)
{
    public static TestUser Create(string? name = null)
    {
        var userName = name ?? $"user_{Guid.NewGuid():N}"[..13];
        return new TestUser(Guid.NewGuid(), userName, $"{userName} Display");
    }
}
