namespace MediaPlatform.Search.Api.Indexing;

/// <summary>
/// One index per document type. Code always reads and writes through the alias
/// (<c>posts</c>); the alias points to a versioned physical index (<c>posts-v1</c>).
/// To change a mapping: bump <see cref="IndexDefinition.Version"/>, create the new index,
/// reindex into it, then move the alias — clients never notice.
/// </summary>
public sealed record IndexDefinition(string Alias, string DocumentType, int Version, string MappingResource)
{
    public string PhysicalName => $"{Alias}-v{Version}";
}

public static class SearchIndices
{
    public static readonly IndexDefinition Posts = new("posts", DocumentTypes.Post, 1, "posts.json");
    public static readonly IndexDefinition Videos = new("videos", DocumentTypes.Video, 1, "videos.json");
    public static readonly IndexDefinition Users = new("users", DocumentTypes.User, 1, "users.json");

    public static readonly IReadOnlyList<IndexDefinition> All = [Posts, Videos, Users];
}

/// <summary>Values of the <c>type</c> keyword field stored in every document.</summary>
public static class DocumentTypes
{
    public const string Post = "post";
    public const string Video = "video";
    public const string User = "user";

    public static readonly IReadOnlyList<string> All = [Post, Video, User];
}
