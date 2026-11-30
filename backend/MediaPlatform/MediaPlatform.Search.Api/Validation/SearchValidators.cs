using FluentValidation;
using MediaPlatform.Search.Api.Search;

namespace MediaPlatform.Search.Api.Validation;

public sealed class SearchQueryValidator : AbstractValidator<SearchQuery>
{
    public const int MaxPageSize = 50;
    // Elasticsearch refuses from + size > 10 000 (index.max_result_window).
    public const int MaxPage = 100;

    public SearchQueryValidator()
    {
        RuleFor(x => x.Q).ValidSearchText();
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.Sort).IsInEnum();
        RuleFor(x => x.Page).InclusiveBetween(1, MaxPage);
        RuleFor(x => x.PageSize).InclusiveBetween(1, MaxPageSize);
    }
}

public sealed class SuggestQueryValidator : AbstractValidator<SuggestQuery>
{
    public SuggestQueryValidator()
    {
        RuleFor(x => x.Q).ValidSearchText();
    }
}

internal static class SearchRules
{
    public const int MinLength = 2;
    public const int MaxLength = 100;

    public static IRuleBuilderOptions<T, string> ValidSearchText<T>(this IRuleBuilder<T, string> rule) =>
        rule.Must(q => !string.IsNullOrWhiteSpace(q)).WithMessage("Search text is required.")
            .Must(q => q.Trim().Length >= MinLength).WithMessage($"Search text must be at least {MinLength} characters.")
            .MaximumLength(MaxLength);
}
