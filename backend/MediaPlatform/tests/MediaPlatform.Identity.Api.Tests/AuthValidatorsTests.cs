using FluentValidation.TestHelper;
using MediaPlatform.Identity.Api.Controllers;
using MediaPlatform.Identity.Api.Validation;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace MediaPlatform.Identity.Api.Tests;

public class RegisterRequestValidatorTests
{
    // Mirrors Program.cs: only the minimum length is enforced.
    private readonly RegisterRequestValidator _validator = new(Options.Create(new IdentityOptions
    {
        Password = { RequiredLength = 6, RequireDigit = false, RequireLowercase = false, RequireUppercase = false, RequireNonAlphanumeric = false }
    }));

    private static RegisterRequest Valid() => new("john_doe", "john@example.com", "John Doe", "secret1");

    [Fact]
    public void Valid_request_passes() =>
        _validator.TestValidate(Valid()).ShouldNotHaveAnyValidationErrors();

    [Theory]
    [InlineData("")]
    [InlineData("ab")]                                  // shorter than UserNameMinLength
    [InlineData("this_user_name_is_way_too_long_for_us")] // longer than UserNameMaxLength
    [InlineData("john doe")]                            // space is not an allowed Identity character
    [InlineData("john<script>")]
    public void Invalid_user_name_fails(string userName) =>
        _validator.TestValidate(Valid() with { UserName = userName })
            .ShouldHaveValidationErrorFor(x => x.UserName);

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    public void Invalid_email_fails(string email) =>
        _validator.TestValidate(Valid() with { Email = email })
            .ShouldHaveValidationErrorFor(x => x.Email);

    [Fact]
    public void Empty_email_reports_a_single_error()
    {
        // CascadeMode.Stop (set globally by AddRequestValidation) must not report "invalid email" on top of "empty".
        FluentValidation.ValidatorOptions.Global.DefaultRuleLevelCascadeMode = FluentValidation.CascadeMode.Stop;

        var result = _validator.TestValidate(Valid() with { Email = "" });

        Assert.Single(result.Errors, e => e.PropertyName == nameof(RegisterRequest.Email));
    }

    [Fact]
    public void Password_shorter_than_identity_minimum_fails() =>
        _validator.TestValidate(Valid() with { Password = "12345" })
            .ShouldHaveValidationErrorFor(x => x.Password);

    [Fact]
    public void Password_longer_than_max_fails() =>
        _validator.TestValidate(Valid() with { Password = new string('a', AuthLimits.PasswordMaxLength + 1) })
            .ShouldHaveValidationErrorFor(x => x.Password);

    [Fact]
    public void Empty_display_name_fails() =>
        _validator.TestValidate(Valid() with { DisplayName = "" })
            .ShouldHaveValidationErrorFor(x => x.DisplayName);
}

public class LoginRequestValidatorTests
{
    private readonly LoginRequestValidator _validator = new();

    [Fact]
    public void Valid_request_passes() =>
        _validator.TestValidate(new LoginRequest("john@example.com", "x")).ShouldNotHaveAnyValidationErrors();

    [Fact]
    public void Empty_fields_fail()
    {
        var result = _validator.TestValidate(new LoginRequest("", ""));

        result.ShouldHaveValidationErrorFor(x => x.Email);
        result.ShouldHaveValidationErrorFor(x => x.Password);
    }
}
