using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ApiShape.AspNetCore;

/// <summary>
/// Replaces a successful <see cref="ObjectResult"/> with a <see cref="SelectedJsonResult"/> when the request names fields
/// (<c>?fields=...</c>) and accepts JSON. The DTO type comes from <see cref="ApiShapeAttribute.TargetType"/>, or else from
/// the value itself (its element type, for a collection). Results the filter cannot shape are left untouched.
/// Register it for all controllers with <see cref="ApiShapeServiceCollectionExtensions.AddApiShapeFilter"/>, or per controller
/// or action with <see cref="ApiShapeAttribute"/>.
/// </summary>
public sealed class ApiShapeResultFilter(FieldSelector selector, IOptions<ApiShapeWebOptions> webOptions) : IAsyncResultFilter
{
    public Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        if (CreateResult(context) is { } result)
            context.Result = result;
        return next();
    }

    private IActionResult? CreateResult(ResultExecutingContext context)
    {
        var metadata = context.ActionDescriptor.EndpointMetadata;
        if (metadata.OfType<SkipApiShapeAttribute>().Any())
            return null;

        if (context.Result is not ObjectResult { Value: { } value } objectResult)
            return null;

        var attribute = metadata.OfType<ApiShapeAttribute>().LastOrDefault();
        if (!SelectionTarget.TryResolve(context.HttpContext.Request, value, objectResult.StatusCode, attribute?.TargetType,
                attribute?.DefaultFields, webOptions.Value, out var targetType, out var expression))
            return null;

        try
        {
            selector.ValidateFieldExpression(expression);
        }
        catch (FormatException exception)
        {
            var problemDetailsFactory = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
            var problem = problemDetailsFactory.CreateProblemDetails(context.HttpContext, StatusCodes.Status400BadRequest,
                "The field selection is invalid.", detail: exception.Message);
            return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest };
        }

        return new SelectedJsonResult(value, targetType, expression, objectResult.StatusCode);
    }
}

/// <summary>
/// Turns on field selection for a controller or action, optionally naming the DTO type that shapes the JSON.
/// Not needed for the DTO type when the action already returns DTOs; on an action it overrides its controller.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class ApiShapeAttribute : Attribute, IFilterFactory
{
    public ApiShapeAttribute()
    {
    }

    /// <param name="targetType">The DTO type whose JSON contract shapes the output, when the action returns other objects (e.g. entities).</param>
    public ApiShapeAttribute(Type targetType)
    {
        ArgumentNullException.ThrowIfNull(targetType);
        TargetType = targetType;
    }

    public Type? TargetType { get; }

    /// <summary>The expression used when the request names no fields; overrides <see cref="ApiShapeWebOptions.DefaultFieldExpression"/>.</summary>
    public string? DefaultFields { get; set; }

    public bool IsReusable => true;

    public IFilterMetadata CreateInstance(IServiceProvider serviceProvider)
        => ActivatorUtilities.CreateInstance<ApiShapeResultFilter>(serviceProvider);
}

/// <summary>Turns field selection off for a controller or action, also when the filter is registered globally.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class SkipApiShapeAttribute : Attribute
{
}
