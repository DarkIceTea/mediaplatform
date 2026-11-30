using FluentValidation;
using MediaPlatform.Content.Api.Controllers;

namespace MediaPlatform.Content.Api.Validation;

public sealed class CreateCommentRequestValidator : AbstractValidator<CreateCommentRequest>
{
    public const int TextMaxLength = 2000;

    public CreateCommentRequestValidator()
    {
        RuleFor(x => x.Text).NotEmpty().MaximumLength(TextMaxLength);

        // A comment belongs to exactly one target: a post or a video.
        RuleFor(x => x.PostId)
            .Must((request, postId) => postId.HasValue != request.VideoId.HasValue)
            .WithMessage("Exactly one of 'postId' or 'videoId' must be specified.");

        RuleFor(x => x.PostId).NotEqual(Guid.Empty).When(x => x.PostId.HasValue);
        RuleFor(x => x.VideoId).NotEqual(Guid.Empty).When(x => x.VideoId.HasValue);
        RuleFor(x => x.ParentCommentId).NotEqual(Guid.Empty).When(x => x.ParentCommentId.HasValue);
    }
}

public sealed class GetCommentsQueryValidator : AbstractValidator<GetCommentsQuery>
{
    public GetCommentsQueryValidator()
    {
        RuleFor(x => x.PostId)
            .Must((query, postId) => postId.HasValue != query.VideoId.HasValue)
            .WithMessage("Exactly one of 'postId' or 'videoId' must be specified.");
    }
}
