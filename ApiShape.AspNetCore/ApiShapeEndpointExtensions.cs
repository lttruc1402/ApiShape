using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ApiShape.AspNetCore;

namespace Microsoft.AspNetCore.Builder;

/// <summary>Opts minimal API endpoints and route groups into field selection.</summary>
public static class ApiShapeEndpointExtensions
{
    /// <summary>
    /// Adds an <see cref="ApiShapeEndpointFilter"/> to the endpoint or group: its responses follow <c>?fields=...</c>, shaped
    /// by <paramref name="targetType"/> (or the returned value's own type when null). Requires <c>services.AddApiShape()</c>.
    /// </summary>
    public static TBuilder WithApiShape<TBuilder>(this TBuilder builder, Type? targetType = null, string? defaultFields = null)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddEndpointFilter(new ApiShapeEndpointFilter(targetType, defaultFields));
    }

    /// <inheritdoc cref="WithApiShape{TBuilder}(TBuilder, Type?, string?)"/>
    /// <typeparam name="TTarget">The DTO type whose JSON contract shapes the output.</typeparam>
    public static RouteHandlerBuilder WithApiShape<TTarget>(this RouteHandlerBuilder builder, string? defaultFields = null)
        where TTarget : class, new()
        => builder.WithApiShape(typeof(TTarget), defaultFields);

    /// <inheritdoc cref="WithApiShape{TBuilder}(TBuilder, Type?, string?)"/>
    /// <typeparam name="TTarget">The DTO type whose JSON contract shapes the output.</typeparam>
    public static RouteGroupBuilder WithApiShape<TTarget>(this RouteGroupBuilder builder, string? defaultFields = null)
        where TTarget : class, new()
        => builder.WithApiShape(typeof(TTarget), defaultFields);
}
