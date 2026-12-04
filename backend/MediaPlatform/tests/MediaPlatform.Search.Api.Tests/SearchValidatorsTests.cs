using FluentValidation.TestHelper;
using MediaPlatform.Search.Api.Search;
using MediaPlatform.Search.Api.Validation;

namespace MediaPlatform.Search.Api.Tests;

public class SearchQueryValidatorTests
{
    private readonly SearchQueryValidator _validator = new();

    [Theory]
    [InlineData("ab")]
    [InlineData("  ab  ")]          // length is checked after trimming
    [InlineData("программирование")]
    public void Valid_text_passes(string q) =>
        _validator.TestValidate(new SearchQuery { Q = q }).ShouldNotHaveAnyValidationErrors();

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a")]
    [InlineData(" a ")]
    public void Missing_or_too_short_text_fails(string q) =>
        _validator.TestValidate(new SearchQuery { Q = q }).ShouldHaveValidationErrorFor(x => x.Q);

    [Fact]
    public void Too_long_text_fails() =>
        _validator.TestValidate(new SearchQuery { Q = new string('q', 101) }).ShouldHaveValidationErrorFor(x => x.Q);

    [Theory]
    [InlineData(0)]
    [InlineData(SearchQueryValidator.MaxPage + 1)]
    public void Page_out_of_range_fails(int page) =>
        _validator.TestValidate(new SearchQuery { Q = "ab", Page = page }).ShouldHaveValidationErrorFor(x => x.Page);

    [Theory]
    [InlineData(0)]
    [InlineData(SearchQueryValidator.MaxPageSize + 1)]
    public void Page_size_out_of_range_fails(int pageSize) =>
        _validator.TestValidate(new SearchQuery { Q = "ab", PageSize = pageSize }).ShouldHaveValidationErrorFor(x => x.PageSize);

    [Fact]
    public void Deepest_allowed_page_stays_inside_the_elasticsearch_result_window() =>
        // from + size must not exceed index.max_result_window (10 000).
        Assert.True(SearchQueryValidator.MaxPage * SearchQueryValidator.MaxPageSize <= 10_000);

    [Fact]
    public void Undefined_enum_values_fail()
    {
        var result = _validator.TestValidate(new SearchQuery { Q = "ab", Type = (SearchType)42, Sort = (SearchSort)42 });

        result.ShouldHaveValidationErrorFor(x => x.Type);
        result.ShouldHaveValidationErrorFor(x => x.Sort);
    }
}

public class SuggestQueryValidatorTests
{
    private readonly SuggestQueryValidator _validator = new();

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    public void Too_short_text_fails(string q) =>
        _validator.TestValidate(new SuggestQuery { Q = q }).ShouldHaveValidationErrorFor(x => x.Q);

    [Fact]
    public void Two_characters_pass() =>
        _validator.TestValidate(new SuggestQuery { Q = "ab" }).ShouldNotHaveAnyValidationErrors();
}
