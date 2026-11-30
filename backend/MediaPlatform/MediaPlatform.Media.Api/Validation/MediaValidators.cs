using FluentValidation;
using MediaPlatform.Media.Api.Controllers;

namespace MediaPlatform.Media.Api.Validation;

public sealed class UploadImageRequestValidator : AbstractValidator<UploadImageRequest>
{
    public const long MaxImageBytes = 10 * 1024 * 1024;

    // No SVG: it can carry scripts and images are served from the public bucket.
    private static readonly HashSet<string> AllowedContentTypes =
        new(StringComparer.OrdinalIgnoreCase) { "image/jpeg", "image/png", "image/gif", "image/webp" };

    private static readonly HashSet<string> AllowedExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".webp" };

    public UploadImageRequestValidator()
    {
        RuleFor(x => x.File).NotNull().DependentRules(() =>
        {
            RuleFor(x => x.File.Length)
                .GreaterThan(0).WithMessage("File is empty.")
                .LessThanOrEqualTo(MaxImageBytes).WithMessage($"Image must be at most {MaxImageBytes / 1024 / 1024} MB.")
                .OverridePropertyName("file");

            RuleFor(x => x.File.ContentType)
                .Must(AllowedContentTypes.Contains)
                .WithMessage("Only JPEG, PNG, GIF and WebP images are supported.")
                .OverridePropertyName("file");

            RuleFor(x => x.File.FileName)
                .Must(name => AllowedExtensions.Contains(Path.GetExtension(name)))
                .WithMessage("Only .jpg, .jpeg, .png, .gif and .webp files are supported.")
                .OverridePropertyName("file");
        });
    }
}

public sealed class UploadVideoRequestValidator : AbstractValidator<UploadVideoRequest>
{
    public const int TitleMaxLength = 200;
    public const int DescriptionMaxLength = 5000;

    // Formats FFmpeg handles and browsers can play or at least upload with a video/* type.
    private static readonly HashSet<string> AllowedExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".webm", ".mov", ".mkv", ".avi", ".m4v" };

    public UploadVideoRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(TitleMaxLength);
        RuleFor(x => x.Description).MaximumLength(DescriptionMaxLength);

        // The 500 MB upper bound is enforced by Kestrel/[RequestSizeLimit] before binding.
        RuleFor(x => x.File).NotNull().DependentRules(() =>
        {
            RuleFor(x => x.File.Length)
                .GreaterThan(0).WithMessage("File is empty.")
                .OverridePropertyName("file");

            RuleFor(x => x.File.ContentType)
                .Must(type => type.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
                .WithMessage("Only video files are supported.")
                .OverridePropertyName("file");

            RuleFor(x => x.File.FileName)
                .Must(name => AllowedExtensions.Contains(Path.GetExtension(name)))
                .WithMessage("Supported formats: .mp4, .webm, .mov, .mkv, .avi, .m4v.")
                .OverridePropertyName("file");
        });
    }
}

public sealed class GetVideosQueryValidator : AbstractValidator<GetVideosQuery>
{
    public const int MaxPageSize = 50;

    public GetVideosQueryValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, MaxPageSize);
    }
}
