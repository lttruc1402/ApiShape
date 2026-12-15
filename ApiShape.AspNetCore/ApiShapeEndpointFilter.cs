using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ApiShape.AspNetCore;

/// <summary>
/// Minimal API filter that writes a handler's value as a <see cref="SelectedJsonResult"/> when the request names fields
/// (<c>?fields=...</c>) and accepts JSON. It runs only on the endpoints and groups it is added to, with
/// <see cref="Microsoft.AspNetCore.Builder.ApiShapeEndpointExtensions.WithApiShape{TBuilder}(TBuilder, Type?, string?)"/>.
/// </summary>
/// <remarks>
/// Handlers may return the value itself, <see cref="Ok{TValue}"/> or <see cref="JsonHttpResult{TValue}"/>. Any other
/// <see cref="IResult"/> (errors, <c>Created</c> with its location, files) is returned untouched, and so is a request without
/// fields, unless a default expression applies.
/// </remarks>
public sealed class ApiShapeEndpointFilter : IEndpointFilter
{
    /// <param name="targetType">The DTO type whose JSON contract shapes the output; inferred from the value when null.</param>
    /// <param name="defaultFields">The expression used when the request names no fields; overrides <see cref="ApiShapeWebOptions.DefaultFieldExpression"/>.</param>
    public ApiShapeEndpointFilter(Type? targetType = null, string? defaultFields = null)
    {
        if (targetType is not null && !FieldSelector.IsValidTargetType(targetType))
            throw new ArgumentException($"'{targetType}' must be a concrete class with a public parameterless constructor.", nameof(targetType));

        TargetType = targetType;
        DefaultFields = defaultFields;
    }

    public Type? TargetType { get; }
    public string? DefaultFields { get; }

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var result = await next(context);
        if (result is null or SelectedJsonResult)
            return result;

        var value = result;
        int? statusCode = null;
        if (result is IResult)
        {
            if (!IsPlainValueResult(result.GetType()) || result is not IValueHttpResult { Value: { } inner })
                return result;
            value = inner;
            statusCode = (result as IStatusCodeHttpResult)?.StatusCode;
        }

        var httpContext = context.HttpContext;
        var webOptions = httpContext.RequestServices.GetService<IOptions<ApiShapeWebOptions>>()?.Value ?? new ApiShapeWebOptions();
        if (!SelectionTarget.TryResolve(httpContext.Request, value, statusCode, TargetType, DefaultFields, webOptions,
                out var targetType, out var expression))
            return result;

        // SelectedJsonResult answers a malformed expression with a 400 problem details response.
        return new SelectedJsonResult(value, targetType, expression, statusCode);
    }

    /// <summary>Results that carry nothing but a value and a status code, so they can be rewritten without losing anything.</summary>
    private static bool IsPlainValueResult(Type type)
        => type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(Ok<>) || type.GetGenericTypeDefinition() == typeof(JsonHttpResult<>));
}
