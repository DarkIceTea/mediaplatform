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
        services.Configure<MvcOptions>(options => options.Filters.Add<ValidationFilter>());
        return services;
    }
}
