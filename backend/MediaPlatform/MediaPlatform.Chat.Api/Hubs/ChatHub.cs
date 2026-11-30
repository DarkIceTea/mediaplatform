using System.Security.Claims;
using MediaPlatform.Chat.Api.Data;
using MediaPlatform.Chat.Api.Entities;
using MediaPlatform.Chat.Api.Validation;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace MediaPlatform.Chat.Api.Hubs;

[Authorize]
public class ChatHub : Hub
{
    private readonly ChatDbContext _context;
    private readonly IValidator<SendMessageCommand> _validator;

    public ChatHub(ChatDbContext context, IValidator<SendMessageCommand> validator)
    {
        _context = context;
        _validator = validator;
    }

    public async Task SendMessage(Guid receiverId, string content)
    {
        var senderId = Guid.Parse(Context.User?.FindFirstValue(ClaimTypes.NameIdentifier)!);

        // MVC filters don't run for SignalR, so validate here. HubException's message reaches the
        // client (other exceptions are hidden unless DetailedErrors is on).
        var validation = await _validator.ValidateAsync(new SendMessageCommand(senderId, receiverId, content), Context.ConnectionAborted);
        if (!validation.IsValid)
            throw new HubException(string.Join(" ", validation.Errors.Select(e => e.ErrorMessage)));

        var senderName = Context.User?.FindFirstValue("displayName") 
                         ?? Context.User?.FindFirstValue(ClaimTypes.Name) 
                         ?? "Anonymous";

        var message = new ChatMessage
        {
            SenderId = senderId,
            SenderName = senderName,
            ReceiverId = receiverId,
            Content = content.Trim(),
            SentAt = DateTime.UtcNow
        };

        _context.ChatMessages.Add(message);
        await _context.SaveChangesAsync();

        var messageDto = new ChatMessageDto(
            message.Id,
            message.SenderId,
            message.SenderName,
            message.ReceiverId,
            message.Content,
            message.SentAt
        );

        await Clients.User(receiverId.ToString()).SendAsync("ReceiveMessage", messageDto);
        await Clients.Caller.SendAsync("MessageSent", messageDto);
    }
}

public record ChatMessageDto(Guid Id, Guid SenderId, string SenderName, Guid ReceiverId, string Content, DateTime SentAt);