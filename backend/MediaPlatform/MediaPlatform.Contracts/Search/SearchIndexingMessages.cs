namespace MediaPlatform.Contracts.Search;

// Messages that keep the Search.Api index in sync with the source services.
//
// Each message carries the whole public document (an upsert), so Search.Api never calls back
// into the source service and a redelivered message is harmless. Delivery order is not
// guaranteed, so Search.Api uses OccurredAt as an external version: an older message never
// overwrites a newer document.
//
// MassTransit matches messages by full type name, so these types must stay in this namespace.

public record PostIndexed(
    Guid Id,
    string Title,
    string Content,
    string? CoverImageUrl,
    DateTime CreatedAt,
    Guid AuthorId,
    string AuthorName,
    string AuthorDisplayName,
    int LikesCount,
    DateTime OccurredAt);

/// <summary>Sent only for videos in the Ready state; Processing/Failed videos are never indexed.</summary>
public record VideoIndexed(
    Guid Id,
    string Title,
    string? Description,
    string? ThumbnailUrl,
    double DurationSeconds,
    long ViewsCount,
    int LikesCount,
    DateTime CreatedAt,
    Guid AuthorId,
    string AuthorName,
    string AuthorDisplayName,
    DateTime OccurredAt);

/// <summary>Public profile fields only. Never add Email or other private data here.</summary>
public record UserIndexed(
    Guid Id,
    string UserName,
    string DisplayName,
    string? AvatarUrl,
    string? Bio,
    DateTime CreatedAt,
    DateTime OccurredAt);

public static class SearchQueues
{
    /// <summary>
    /// Single queue for all indexing messages. Sources Send here directly
    /// (Azure Service Bus Basic has no topics, so Publish is not an option).
    /// </summary>
    public const string Indexing = "search-indexing";

    public static readonly Uri IndexingAddress = new($"queue:{Indexing}");
}
