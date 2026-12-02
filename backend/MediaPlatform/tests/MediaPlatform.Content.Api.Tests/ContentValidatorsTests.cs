using FluentValidation.TestHelper;
using MediaPlatform.Content.Api.Controllers;
using MediaPlatform.Content.Api.Validation;

namespace MediaPlatform.Content.Api.Tests;

public class CreatePostRequestValidatorTests
{
    private readonly CreatePostRequestValidator _validator = new();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://cdn.example.com/cover.png")]
    [InlineData("http://localhost:9000/media-platform/x.jpg")]
    public void Valid_request_passes(string? coverUrl) =>
        _validator.TestValidate(new CreatePostRequest("Title", "Body", coverUrl)).ShouldNotHaveAnyValidationErrors();

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://example.com/a.png")]
    [InlineData("/relative/path.png")]
    public void Non_http_cover_url_fails(string coverUrl) =>
        _validator.TestValidate(new CreatePostRequest("Title", "Body", coverUrl))
            .ShouldHaveValidationErrorFor(x => x.CoverImageUrl);

    [Fact]
    public void Too_long_title_fails() =>
        _validator.TestValidate(new CreatePostRequest(new string('t', CreatePostRequestValidator.TitleMaxLength + 1), "Body", null))
            .ShouldHaveValidationErrorFor(x => x.Title);

    [Fact]
    public void Empty_title_and_content_fail()
    {
        var result = _validator.TestValidate(new CreatePostRequest("", "", null));

        result.ShouldHaveValidationErrorFor(x => x.Title);
        result.ShouldHaveValidationErrorFor(x => x.Content);
    }
}

public class GetPostsQueryValidatorTests
{
    private readonly GetPostsQueryValidator _validator = new();

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5, GetPostsQueryValidator.MaxPageSize)]
    public void Valid_paging_passes(int page, int pageSize) =>
        _validator.TestValidate(new GetPostsQuery { Page = page, PageSize = pageSize }).ShouldNotHaveAnyValidationErrors();

    [Fact]
    public void Page_zero_fails() =>
        _validator.TestValidate(new GetPostsQuery { Page = 0 }).ShouldHaveValidationErrorFor(x => x.Page);

    [Theory]
    [InlineData(0)]
    [InlineData(GetPostsQueryValidator.MaxPageSize + 1)]
    public void Page_size_out_of_range_fails(int pageSize) =>
        _validator.TestValidate(new GetPostsQuery { PageSize = pageSize }).ShouldHaveValidationErrorFor(x => x.PageSize);
}

public class CreateCommentRequestValidatorTests
{
    private readonly CreateCommentRequestValidator _validator = new();

    [Fact]
    public void Comment_on_a_post_passes() =>
        _validator.TestValidate(new CreateCommentRequest("Nice", Guid.NewGuid(), null, null)).ShouldNotHaveAnyValidationErrors();

    [Fact]
    public void Reply_on_a_video_passes() =>
        _validator.TestValidate(new CreateCommentRequest("Nice", null, Guid.NewGuid(), Guid.NewGuid())).ShouldNotHaveAnyValidationErrors();

    [Fact]
    public void Both_targets_fail() =>
        _validator.TestValidate(new CreateCommentRequest("Nice", Guid.NewGuid(), Guid.NewGuid(), null))
            .ShouldHaveValidationErrorFor(x => x.PostId);

    [Fact]
    public void No_target_fails() =>
        _validator.TestValidate(new CreateCommentRequest("Nice", null, null, null))
            .ShouldHaveValidationErrorFor(x => x.PostId);

    [Fact]
    public void Empty_guid_ids_fail()
    {
        var result = _validator.TestValidate(new CreateCommentRequest("Nice", Guid.Empty, null, Guid.Empty));

        result.ShouldHaveValidationErrorFor(x => x.PostId);
        result.ShouldHaveValidationErrorFor(x => x.ParentCommentId);
    }

    [Fact]
    public void Too_long_text_fails() =>
        _validator.TestValidate(new CreateCommentRequest(new string('x', CreateCommentRequestValidator.TextMaxLength + 1), Guid.NewGuid(), null, null))
            .ShouldHaveValidationErrorFor(x => x.Text);
}

public class GetCommentsQueryValidatorTests
{
    private readonly GetCommentsQueryValidator _validator = new();

    [Fact]
    public void Exactly_one_target_passes() =>
        _validator.TestValidate(new GetCommentsQuery { VideoId = Guid.NewGuid() }).ShouldNotHaveAnyValidationErrors();

    [Fact]
    public void Neither_or_both_targets_fail()
    {
        _validator.TestValidate(new GetCommentsQuery()).ShouldHaveValidationErrorFor(x => x.PostId);
        _validator.TestValidate(new GetCommentsQuery { PostId = Guid.NewGuid(), VideoId = Guid.NewGuid() })
            .ShouldHaveValidationErrorFor(x => x.PostId);
    }
}
