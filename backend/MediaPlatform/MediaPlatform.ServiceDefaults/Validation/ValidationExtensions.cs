using System.Reflection;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace MediaPlatform.ServiceDefaults.Validation;

public static class ValidationExtensions
{
    /// <summary>
    /// Registers all FluentValidation validators from <paramref name="assembly"/> and adds
    /// <see cref="ValidationFilter"/> as a global MVC filter.
    /// </summary>
    public static IServiceCollection AddRequestValidation(this IServiceCollection services, Assembly assembly)
    {
        // One error per property: an empty email reports "must not be empty", not also "invalid email".
        ValidatorOptions.Global.DefaultRuleLevelCascadeMode = CascadeMode.Stop;

        services.AddValidatorsFromAssembly(assembly);
        services.Configure<MvcOptions>(options =>
        {
            options.Filters.Add<ValidationFilter>();
            // Validators are the single source of "required" rules. Otherwise MVC's implicit [Required]
            // on non-nullable properties answers first (PascalCase keys, other errors hidden).
            options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
        });
        return services;
    }
}
