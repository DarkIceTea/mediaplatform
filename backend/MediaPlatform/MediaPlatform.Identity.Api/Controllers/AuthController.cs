using System.Security.Claims;
using MassTransit;
using MediaPlatform.Identity.Api.Entities;
using MediaPlatform.Identity.Api.Messaging;
using MediaPlatform.Identity.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MediaPlatform.Identity.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly UserManager<User> _userManager;
    private readonly JwtTokenService _jwtTokenService;
    private readonly ISendEndpointProvider _sendEndpointProvider;

    public AuthController(UserManager<User> userManager, JwtTokenService jwtTokenService, ISendEndpointProvider sendEndpointProvider)
    {
        _userManager = userManager;
        _jwtTokenService = jwtTokenService;
        _sendEndpointProvider = sendEndpointProvider;
    }

    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request)
    {
        var existingUser = await _userManager.FindByEmailAsync(request.Email);
        if (existingUser != null)
            return BadRequest("User with same email already exists");

        var user = new User
        {
            Id = Guid.NewGuid(),
            UserName = request.UserName,
            Email = request.Email,
            DisplayName = request.DisplayName
        };

        // Outbox without an explicit transaction (Aspire's retrying execution strategy rejects
        // user-initiated ones): Send only adds an OutboxMessage to AuthDbContext, and CreateAsync
        // saves it together with the user in its single SaveChangesAsync. If validation fails,
        // nothing is saved and the scoped DbContext (with the pending message) is discarded.
        await _sendEndpointProvider.SendUserIndexedAsync(user);

        var result = await _userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            // Same 400 ValidationProblem shape as the FluentValidation filter.
            foreach (var error in result.Errors)
                ModelState.AddModelError(FieldFor(error.Code), error.Description);
            return ValidationProblem(ModelState);
        }

        var token = _jwtTokenService.GenerateToken(user);
        SetTokenCookie(token);

        return Ok(new AuthResponse(user.UserName, user.Email, user.DisplayName));
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user == null || !await _userManager.CheckPasswordAsync(user, request.Password))
            return Unauthorized("Invalid username or password");

        var token = _jwtTokenService.GenerateToken(user);
        SetTokenCookie(token);

        return Ok(new AuthResponse(user.UserName ?? "", user.Email ?? "", user.DisplayName));
    }

    [HttpPost("logout")]
    public IActionResult Logout()
    {
        Response.Cookies.Delete("jwt");
        return Ok();
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> GetCurrentUser()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId == null) return Unauthorized();

        var user = await _userManager.FindByIdAsync(userId);
        if (user == null) return NotFound();

        return Ok(new
        {
            user.Id,
            user.UserName,
            user.Email,
            user.DisplayName,
            user.CreatedAt
        });
    }

    // Maps IdentityError codes (PasswordTooShort, DuplicateUserName, InvalidEmail, ...) to request fields.
    private static string FieldFor(string identityErrorCode) => identityErrorCode switch
    {
        _ when identityErrorCode.StartsWith("Password") => "password",
        _ when identityErrorCode.Contains("UserName") => "userName",
        _ when identityErrorCode.Contains("Email") => "email",
        _ => string.Empty
    };

    private void SetTokenCookie(string token)
    {
        var cookieOptions = new CookieOptions
        {
            HttpOnly = true,
            Secure = false,
            SameSite = SameSiteMode.Lax,
            Expires = DateTime.UtcNow.AddHours(2)
        };

        Response.Cookies.Append("jwt", token, cookieOptions);
    }
    [HttpGet("users")]
    public async Task<IActionResult> GetAllUsers()
    {
        var users = await _userManager.Users
            .Select(u => new { u.Id, u.UserName, u.DisplayName })
            .ToListAsync();

        return Ok(users);
    }
}

public record RegisterRequest(string UserName, string Email, string DisplayName, string Password);
public record LoginRequest(string Email, string Password);
public record AuthResponse(string UserName, string Email, string DisplayName);