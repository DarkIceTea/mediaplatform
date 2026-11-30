namespace MediaPlatform.Search.Api.Indexing;

// Shapes stored in Elasticsearch. The client serializes properties in camelCase,
// which must match Indexing/Mappings/*.json (the mappings are "dynamic": "strict",
// so an unknown field is rejected instead of silently indexed).

public sealed record PostDocument(
    string Type,
    Guid Id,
    string Title,
    string Content,
    string? CoverImageUrl,
    DateTime CreatedAt,
    Guid AuthorId,
    string AuthorName,
    string AuthorDisplayName,
    int LikesCount);

public sealed record VideoDocument(
    string Type,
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
    string AuthorDisplayName);

public sealed record UserDocument(
    string Type,
    Guid Id,
    string UserName,
    string DisplayName,
    string? AvatarUrl,
    string? Bio,
    DateTime CreatedAt);
