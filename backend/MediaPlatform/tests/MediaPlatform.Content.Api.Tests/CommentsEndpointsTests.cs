using System.Net;
using System.Net.Http.Json;
using MediaPlatform.Content.Api.Controllers;
using MediaPlatform.Tests.Common;

namespace MediaPlatform.Content.Api.Tests;

public class CommentsEndpointsTests(ContentApiFactory factory) : IClassFixture<ContentApiFactory>
{
    private readonly TestUser _user = TestUser.Create("commenter");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient UserClient => factory.CreateClientFor(_user);

    private async Task<Guid> CreatePostAsync()
    {
        var response = await UserClient.PostAsJsonAsync("/api/posts", new CreatePostRequest("Post", "Body", null), Ct);
        response.EnsureSuccessStatusCode();
        return (await response.ReadJsonAsync<CreatedResponse>()).Id;
    }

    private async Task<CommentDto> CommentAsync(CreateCommentRequest request)
    {
        var response = await UserClient.PostAsJsonAsync("/api/comments", request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadJsonAsync<CommentDto>();
    }

    [Fact]
    public async Task Create_without_cookie_returns_401()
    {
        var response = await factory.CreateAnonymousClient()
            .PostAsJsonAsync("/api/comments", new CreateCommentRequest("Hi", Guid.NewGuid(), null, null), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Create_trims_text_and_copies_author()
    {
        var postId = await CreatePostAsync();

        var comment = await CommentAsync(new CreateCommentRequest("   Hello   ", postId, null, null));

        Assert.Equal("Hello", comment.Text);
        Assert.Equal(new AuthorDto(_user.Id, _user.UserName, _user.DisplayName), comment.Author);
    }

    [Fact]
    public async Task Get_returns_top_level_comments_newest_first_with_replies_oldest_first()
    {
        var postId = await CreatePostAsync();
        var first = await CommentAsync(new CreateCommentRequest("first", postId, null, null));
        var second = await CommentAsync(new CreateCommentRequest("second", postId, null, null));
        var reply1 = await CommentAsync(new CreateCommentRequest("reply 1", postId, null, first.Id));
        var reply2 = await CommentAsync(new CreateCommentRequest("reply 2", postId, null, first.Id));

        var comments = await factory.CreateAnonymousClient()
            .GetFromJsonAsync<List<CommentDto>>($"/api/comments?postId={postId}", HttpTestExtensions.Json, Ct);

        Assert.NotNull(comments);
        Assert.Equal([second.Id, first.Id], comments.Select(c => c.Id)); // replies are not top-level
        var withReplies = comments.Single(c => c.Id == first.Id);
        Assert.Equal([reply1.Id, reply2.Id], withReplies.Replies.Select(r => r.Id));
        Assert.All(withReplies.Replies, r => Assert.Equal(first.Id, r.ParentCommentId));
    }

    [Fact]
    public async Task Video_comments_are_separate_from_post_comments()
    {
        var videoId = Guid.NewGuid(); // no FK to Media.Api's database
        var comment = await CommentAsync(new CreateCommentRequest("on video", null, videoId, null));

        var comments = await UserClient.GetFromJsonAsync<List<CommentDto>>($"/api/comments?videoId={videoId}", HttpTestExtensions.Json, Ct);

        Assert.Equal([comment.Id], comments!.Select(c => c.Id));
    }

    [Theory]
    [InlineData("")]
    [InlineData("?postId=11111111-1111-1111-1111-111111111111&videoId=22222222-2222-2222-2222-222222222222")]
    public async Task Get_requires_exactly_one_target(string query)
    {
        var response = await UserClient.GetAsync($"/api/comments{query}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("postId", (await response.ReadValidationErrorsAsync()).Keys);
    }

    [Fact]
    public async Task Create_with_both_targets_returns_400()
    {
        var response = await UserClient.PostAsJsonAsync("/api/comments",
            new CreateCommentRequest("x", Guid.NewGuid(), Guid.NewGuid(), null), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private sealed record CreatedResponse(Guid Id);
}
