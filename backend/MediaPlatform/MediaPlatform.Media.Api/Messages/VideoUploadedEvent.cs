namespace MediaPlatform.Media.Api.Messages;

/// <param name="VideoId">Id of the <c>Video</c> row in Processing state.</param>
/// <param name="StorageKey">Key of the raw upload in the private staging bucket.</param>
/// <param name="OriginalFileName">File name as sent by the client.</param>
/// <param name="ContentType">Content type as sent by the client.</param>
public record VideoUploadedEvent(Guid VideoId, string StorageKey, string OriginalFileName, string ContentType);

public static class MessagingQueues
{
    /// <summary>
    /// Single queue used on both transports. The controller sends here directly
    /// (Azure Service Bus Basic has no topics, so Publish is not an option).
    /// </summary>
    public const string VideoProcessing = "video-processing";
}
