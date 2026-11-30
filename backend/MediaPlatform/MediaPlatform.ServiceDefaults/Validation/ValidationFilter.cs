using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;

namespace MediaPlatform.ServiceDefaults.Validation;

/// <summary>
/// Runs every registered <see cref="IValidator{T}"/> against each action argument and
/// short-circuits with a 400 ValidationProblem (same shape as [ApiController] model-state errors).
/// Arguments without a validator are skipped.
/// </summary>
public sealed class ValidationFilter : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var services = context.HttpContext.RequestServices;
        var cancellationToken = context.HttpContext.RequestAborted;

        // A separate dictionary, not context.ModelState: ModelState keys are case-insensitive and
        // already hold binder entries such as "PostId", which would hijack our camelCase keys.
        var errors = new ModelStateDictionary();

        foreach (var argument in context.ActionArguments.Values)
        {
            if (argument is null) continue;

            var validatorType = typeof(IValidator<>).MakeGenericType(argument.GetType());
            foreach (var validator in services.GetServices(validatorType).Cast<IValidator>())
            {
                var result = await validator.ValidateAsync(new ValidationContext<object>(argument), cancellationToken);
                foreach (var error in result.Errors)
                {
                    // Keys match the camelCase JSON the client sends.
                    errors.AddModelError(JsonNamingPolicy.CamelCase.ConvertName(error.PropertyName), error.ErrorMessage);
                }
            }
        }

        if (errors.ErrorCount > 0)
        {
            var problem = services.GetRequiredService<ProblemDetailsFactory>()
                .CreateValidationProblemDetails(context.HttpContext, errors);
            context.Result = new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
            return;
        }

        await next();
    }
}
