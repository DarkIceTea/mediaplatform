using FluentValidation.TestHelper;
using MediaPlatform.Chat.Api.Validation;

namespace MediaPlatform.Chat.Api.Tests;

public class SendMessageCommandValidatorTests
{
    private readonly SendMessageCommandValidator _validator = new();

    [Fact]
    public void Valid_message_passes() =>
        _validator.TestValidate(new SendMessageCommand(Guid.NewGuid(), Guid.NewGuid(), "Hi")).ShouldNotHaveAnyValidationErrors();

    [Fact]
    public void Message_to_yourself_fails()
    {
        var id = Guid.NewGuid();

        _validator.TestValidate(new SendMessageCommand(id, id, "Hi"))
            .ShouldHaveValidationErrorFor(x => x.ReceiverId)
            .WithErrorMessage("You can't send a message to yourself.");
    }

    [Fact]
    public void Empty_receiver_fails() =>
        _validator.TestValidate(new SendMessageCommand(Guid.NewGuid(), Guid.Empty, "Hi"))
            .ShouldHaveValidationErrorFor(x => x.ReceiverId);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Empty_content_fails(string? content) =>
        _validator.TestValidate(new SendMessageCommand(Guid.NewGuid(), Guid.NewGuid(), content))
            .ShouldHaveValidationErrorFor(x => x.Content);

    [Fact]
    public void Too_long_content_fails() =>
        _validator.TestValidate(new SendMessageCommand(Guid.NewGuid(), Guid.NewGuid(), new string('x', SendMessageCommandValidator.ContentMaxLength + 1)))
            .ShouldHaveValidationErrorFor(x => x.Content);
}
