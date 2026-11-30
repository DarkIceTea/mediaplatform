using FluentValidation;
using MediaPlatform.Content.Api.Controllers;

namespace MediaPlatform.Content.Api.Validation;

public sealed class CreatePostRequestValidator : AbstractValidator<CreatePostRequest>
{
    public const int TitleMaxLength = 200;
    public const int ContentMaxLength = 50_000;
    public const int CoverImageUrlMaxLength = 2048;

    public CreatePostRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(TitleMaxLength);
        RuleFor(x => x.Content).NotEmpty().MaximumLength(ContentMaxLength);

        RuleFor(x => x.CoverImageUrl)
            .MaximumLength(CoverImageUrlMaxLength)
            .Must(BeAbsoluteHttpUrl).WithMessage("'{PropertyName}' must be an absolute http(s) URL.")
            .When(x => !string.IsNullOrEmpty(x.CoverImageUrl));
    }

    private static bool BeAbsoluteHttpUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}

public sealed class GetPostsQueryValidator : AbstractValidator<GetPostsQuery>
{
    public const int MaxPageSize = 50;

    public GetPostsQueryValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, MaxPageSize);
    }
}
