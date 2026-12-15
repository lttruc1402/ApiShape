using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace ApiShape.AspNetCore;

/// <summary>Helpers shared by <see cref="SelectedJsonResult"/> and <see cref="ApiShapeResultFilter"/>.</summary>
internal static class SelectionTarget
{
    /// <summary>What a value's runtime type looks like as a response body; computed once per type.</summary>
    private sealed record TypeShape(bool IsSequence, Type? ElementType, Type? InferredTarget);

    private static readonly ConcurrentDictionary<Type, TypeShape> Shapes = new();

    private static TypeShape GetShape(Type type) => Shapes.GetOrAdd(type, static type =>
    {
        var isSequence = type != typeof(string)
            && (typeof(IEnumerable).IsAssignableFrom(type) || FindAsyncEnumerable(type) is not null);
        var elementType = isSequence ? FindElementType(type) : null;
        var candidate = isSequence ? elementType : type;
        var inferred = candidate is not null && FieldSelector.IsValidTargetType(candidate) ? candidate : null;
        return new TypeShape(isSequence, elementType, inferred);
    });

    /// <summary>
    /// The DTO type a value is shaped by when none is given: the element type of a collection, otherwise the value's own type.
    /// Null when that type cannot be a selection target.
    /// </summary>
    public static Type? Infer(object value) => GetShape(value.GetType()).InferredTarget;

    /// <summary>Whether <paramref name="value"/> is written as a JSON array of <paramref name="targetType"/> objects.</summary>
    public static bool IsSequence(object value, Type? targetType)
        => (targetType is null || !typeof(IEnumerable).IsAssignableFrom(targetType)) && GetShape(value.GetType()).IsSequence;

    public static Type? GetElementType(Type sequenceType) => GetShape(sequenceType).ElementType;

    private static Type? FindElementType(Type sequenceType)
    {
        if (FindAsyncEnumerable(sequenceType) is { } asyncEnumerable)
            return asyncEnumerable.GenericTypeArguments[0];

        if (sequenceType.IsArray)
            return sequenceType.GetElementType();

        var enumerables = sequenceType.GetInterfaces()
            .Where(type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            .Take(2)
            .ToArray();
        return enumerables.Length == 1 ? enumerables[0].GenericTypeArguments[0] : null;
    }

    private static Type? FindAsyncEnumerable(Type type)
        => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>)
            ? type
            : type.GetInterfaces().FirstOrDefault(candidate => candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>));

    /// <summary>
    /// Decides whether a handler's value is shaped: it must be a successful result, the request must name fields (or a default
    /// must apply) and accept JSON, and a DTO type must be configured or inferable. The expression is not validated here.
    /// </summary>
    public static bool TryResolve(HttpRequest request, object value, int? statusCode, Type? configuredTarget, string? defaultFields,
        ApiShapeWebOptions options, [NotNullWhen(true)] out Type? targetType, [NotNullWhen(true)] out string? expression)
    {
        targetType = null;
        expression = null;
        if (value is ProblemDetails || statusCode is < 200 or > 299)
            return false;

        expression = ReadFieldExpression(request, options) ?? defaultFields ?? options.DefaultFieldExpression;
        if (expression is null || !AcceptsJson(request))
            return false;

        targetType = configuredTarget ?? Infer(value);
        return targetType is not null;
    }

    /// <summary>The field expression in the request's query string, or null when there is none.</summary>
    public static string? ReadFieldExpression(HttpRequest request, ApiShapeWebOptions options)
    {
        if (!request.Query.TryGetValue(options.QueryParameterName, out var values))
            return null;

        // Repeated parameters (?fields=id&fields=name) are joined as one list.
        var expression = values.Count == 1 ? values[0] : string.Join(',', values.Where(value => !string.IsNullOrWhiteSpace(value)));
        return string.IsNullOrWhiteSpace(expression) ? null : expression;
    }

    /// <summary>Whether the client accepts a JSON response: no Accept header, a wildcard, or a JSON media type.</summary>
    public static bool AcceptsJson(HttpRequest request)
    {
        var accept = request.GetTypedHeaders().Accept;
        if (accept is null || accept.Count == 0)
            return true;

        foreach (var mediaType in accept)
        {
            if (mediaType.Quality == 0)
                continue;
            if (mediaType.MatchesAllTypes || mediaType.MatchesAllSubTypes && mediaType.Type.Equals("application", StringComparison.OrdinalIgnoreCase))
                return true;
            if (mediaType.SubType.Equals("json", StringComparison.OrdinalIgnoreCase) || mediaType.Suffix.Equals("json", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
