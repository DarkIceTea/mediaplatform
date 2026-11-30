using MassTransit;
using MediaPlatform.Contracts.Search;
using MediaPlatform.Search.Api.Indexing;

namespace MediaPlatform.Search.Api.Consumers;

// All three consumers share the search-indexing queue (see Program.cs).
// They only map the message to a document; versioning and errors live in SearchDocumentWriter.

public sealed class PostIndexedConsumer(SearchDocumentWriter writer) : IConsumer<PostIndexed>
{
    public Task Consume(ConsumeContext<PostIndexed> context)
    {
        var m = context.Message;
        var document = new PostDocument(
            DocumentTypes.Post, m.Id, m.Title, m.Content, m.CoverImageUrl, m.CreatedAt,
            m.AuthorId, m.AuthorName, m.AuthorDisplayName, m.LikesCount);

        return writer.UpsertAsync(SearchIndices.Posts, m.Id, document, m.OccurredAt, context.CancellationToken);
    }
}

public sealed class VideoIndexedConsumer(SearchDocumentWriter writer) : IConsumer<VideoIndexed>
{
    public Task Consume(ConsumeContext<VideoIndexed> context)
    {
        var m = context.Message;
        var document = new VideoDocument(
            DocumentTypes.Video, m.Id, m.Title, m.Description, m.ThumbnailUrl, m.DurationSeconds,
            m.ViewsCount, m.LikesCount, m.CreatedAt, m.AuthorId, m.AuthorName, m.AuthorDisplayName);

        return writer.UpsertAsync(SearchIndices.Videos, m.Id, document, m.OccurredAt, context.CancellationToken);
    }
}

public sealed class UserIndexedConsumer(SearchDocumentWriter writer) : IConsumer<UserIndexed>
{
    public Task Consume(ConsumeContext<UserIndexed> context)
    {
        var m = context.Message;
        var document = new UserDocument(
            DocumentTypes.User, m.Id, m.UserName, m.DisplayName, m.AvatarUrl, m.Bio, m.CreatedAt);

        return writer.UpsertAsync(SearchIndices.Users, m.Id, document, m.OccurredAt, context.CancellationToken);
    }
}
