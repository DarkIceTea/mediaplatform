using FluentValidation;

namespace MediaPlatform.Chat.Api.Validation;

/// <summary>Input of <c>ChatHub.SendMessage</c>, with the sender taken from the JWT.</summary>
public record SendMessageCommand(Guid SenderId, Guid ReceiverId, string? Content);

public sealed class SendMessageCommandValidator : AbstractValidator<SendMessageCommand>
{
    public const int ContentMaxLength = 2000;

    public SendMessageCommandValidator()
    {
        RuleFor(x => x.ReceiverId)
            .NotEmpty()
            .NotEqual(x => x.SenderId).WithMessage("You can't send a message to yourself.");

        RuleFor(x => x.Content).NotEmpty().MaximumLength(ContentMaxLength);
    }
}
