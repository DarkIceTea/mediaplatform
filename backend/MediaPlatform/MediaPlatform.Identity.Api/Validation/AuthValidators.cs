using FluentValidation;
using MediaPlatform.Identity.Api.Controllers;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace MediaPlatform.Identity.Api.Validation;

public static class AuthLimits
{
    public const int UserNameMinLength = 3;
    public const int UserNameMaxLength = 32;
    public const int DisplayNameMaxLength = 64;
    public const int EmailMaxLength = 256;     // AspNetUsers.Email column length
    public const int PasswordMaxLength = 128;  // caps hashing cost of oversized inputs
}

public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    // Password length and allowed user-name characters come from IdentityOptions,
    // so these rules can't drift from what UserManager enforces.
    public RegisterRequestValidator(IOptions<IdentityOptions> identityOptions)
    {
        var options = identityOptions.Value;
        var allowedUserNameChars = options.User.AllowedUserNameCharacters;

        RuleFor(x => x.UserName)
            .NotEmpty()
            .Length(AuthLimits.UserNameMinLength, AuthLimits.UserNameMaxLength)
            .Must(name => string.IsNullOrEmpty(allowedUserNameChars) || name.All(allowedUserNameChars.Contains))
            .WithMessage("'{PropertyName}' may contain only letters, digits and - . _ @ +");

        RuleFor(x => x.Email)
            .NotEmpty()
            .MaximumLength(AuthLimits.EmailMaxLength)
            .EmailAddress();

        RuleFor(x => x.DisplayName)
            .NotEmpty()
            .MaximumLength(AuthLimits.DisplayNameMaxLength);

        RuleFor(x => x.Password)
            .NotEmpty()
            .MinimumLength(options.Password.RequiredLength)
            .MaximumLength(AuthLimits.PasswordMaxLength);
    }
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(AuthLimits.EmailMaxLength).EmailAddress();
        RuleFor(x => x.Password).NotEmpty().MaximumLength(AuthLimits.PasswordMaxLength);
    }
}
