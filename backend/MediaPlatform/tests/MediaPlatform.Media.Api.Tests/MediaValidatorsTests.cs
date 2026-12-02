using FluentValidation.TestHelper;
using MediaPlatform.Media.Api.Controllers;
using MediaPlatform.Media.Api.Validation;

namespace MediaPlatform.Media.Api.Tests;

public class UploadImageRequestValidatorTests
{
    private readonly UploadImageRequestValidator _validator = new();

    [Theory]
    [InlineData("photo.jpg", "image/jpeg")]
    [InlineData("photo.PNG", "image/png")]
    [InlineData("anim.gif", "image/gif")]
    [InlineData("pic.webp", "image/webp")]
    public void Supported_images_pass(string name, string type) =>
        _validator.TestValidate(new UploadImageRequest(TestFiles.Create(name, type))).ShouldNotHaveAnyValidationErrors();

    [Theory]
    [InlineData("logo.svg", "image/svg+xml")] // SVG can carry scripts and is served from the public bucket
    [InlineData("doc.pdf", "application/pdf")]
    [InlineData("photo.jpg", "text/html")]     // extension alone is not enough
    [InlineData("photo.exe", "image/png")]     // content type alone is not enough
    public void Unsupported_files_fail_under_the_file_key(string name, string type) =>
        _validator.TestValidate(new UploadImageRequest(TestFiles.Create(name, type)))
            .ShouldHaveValidationErrorFor("file");

    [Fact]
    public void Empty_file_fails() =>
        _validator.TestValidate(new UploadImageRequest(TestFiles.Create("a.png", "image/png", length: 0)))
            .ShouldHaveValidationErrorFor("file").WithErrorMessage("File is empty.");

    [Fact]
    public void File_over_10_mb_fails() =>
        _validator.TestValidate(new UploadImageRequest(TestFiles.Create("a.png", "image/png", UploadImageRequestValidator.MaxImageBytes + 1)))
            .ShouldHaveValidationErrorFor("file");

    [Fact]
    public void Missing_file_fails_without_throwing() =>
        _validator.TestValidate(new UploadImageRequest(null!)).ShouldHaveValidationErrorFor(x => x.File);
}

public class UploadVideoRequestValidatorTests
{
    private readonly UploadVideoRequestValidator _validator = new();

    [Theory]
    [InlineData("clip.mp4", "video/mp4")]
    [InlineData("clip.webm", "video/webm")]
    [InlineData("clip.MOV", "video/quicktime")]
    public void Supported_videos_pass(string name, string type) =>
        _validator.TestValidate(new UploadVideoRequest("Title", null, TestFiles.Create(name, type))).ShouldNotHaveAnyValidationErrors();

    [Theory]
    [InlineData("clip.mp4", "application/octet-stream")]
    [InlineData("clip.exe", "video/mp4")]
    public void Unsupported_files_fail(string name, string type) =>
        _validator.TestValidate(new UploadVideoRequest("Title", null, TestFiles.Create(name, type)))
            .ShouldHaveValidationErrorFor("file");

    [Fact]
    public void Title_and_description_limits_apply()
    {
        var result = _validator.TestValidate(new UploadVideoRequest(
            "", new string('d', UploadVideoRequestValidator.DescriptionMaxLength + 1), TestFiles.Create("a.mp4", "video/mp4")));

        result.ShouldHaveValidationErrorFor(x => x.Title);
        result.ShouldHaveValidationErrorFor(x => x.Description);
    }
}

public class GetVideosQueryValidatorTests
{
    private readonly GetVideosQueryValidator _validator = new();

    [Fact]
    public void Defaults_pass() => _validator.TestValidate(new GetVideosQuery()).ShouldNotHaveAnyValidationErrors();

    [Fact]
    public void Out_of_range_paging_fails()
    {
        var result = _validator.TestValidate(new GetVideosQuery { Page = 0, PageSize = GetVideosQueryValidator.MaxPageSize + 1 });

        result.ShouldHaveValidationErrorFor(x => x.Page);
        result.ShouldHaveValidationErrorFor(x => x.PageSize);
    }
}
