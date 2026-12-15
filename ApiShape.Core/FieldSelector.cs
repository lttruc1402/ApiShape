using System.Text.Json.Serialization;

namespace ApiShape;

/// <summary>
/// Copies the fields named in a field expression from a source object to a new target object.
/// An instance caches reflection data and parsed expressions and is safe to share between threads,
/// so create one per configuration (e.g. as a singleton) and reuse it.
/// </summary>
/// <remarks>
/// Expression syntax: fields separated by <c>,</c>; nested fields in brackets, as in <c>Id,Address[City,Street]</c>;
/// a trailing <c>|i</c> selects every field except the listed ones. Properties are always read from the
/// runtime type of each source object.
/// </remarks>
public sealed partial class FieldSelector
{
    private readonly Func<string, string> _convertPropertyName;
    private readonly FieldSelectorOptions _options;
    private readonly ConcurrentDictionary<string, ParsedFieldSelection> _parsedFieldsByExpression = new(StringComparer.Ordinal);
    private int _cachedExpressionSlots;

    public FieldSelector() : this(new FieldSelectorOptions())
    {
    }

    /// <exception cref="ArgumentException">The options contain invalid delimiters.</exception>
    public FieldSelector(FieldSelectorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Snapshot();
        _convertPropertyName = _options.PropertyNamingPolicy ?? (static propertyName => propertyName);
    }

    internal int CachedExpressionCount => _parsedFieldsByExpression.Count;

    /// <summary>Builds and caches the mapping between two types ahead of the first selection.</summary>
    public FieldSelector PrepareMapping(Type sourceType, Type targetType)
    {
        ArgumentNullException.ThrowIfNull(sourceType);
        ArgumentNullException.ThrowIfNull(targetType);
        if (targetType.IsValueType)
            throw new ArgumentException("The target type must be a class.", nameof(targetType));

        _ = GetOrCreatePropertyMappings(sourceType, targetType);
        return this;
    }

    /// <inheritdoc cref="PrepareMapping(Type, Type)"/>
    public FieldSelector PrepareMapping<TSource, TTarget>()
        where TSource : notnull
        where TTarget : class
    {
        _ = GetOrCreatePropertyMappings(typeof(TSource), typeof(TTarget));
        return this;
    }

    /// <summary>Copies the named fields of every source into a new target.</summary>
    public List<TTarget> SelectBatch<TSource, TTarget>(IReadOnlyCollection<TSource> sources, string[] fieldNames)
        where TSource : notnull
        where TTarget : class, new()
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(fieldNames);

        List<TTarget> targets = new(sources.Count);
        Type? planType = null;
        PropertyMapping[] plan = [];
        foreach (var source in sources)
        {
            var sourceType = GetSourceType(source);
            if (sourceType != planType)
            {
                plan = ResolveFieldNames(GetOrCreatePropertyMappings(sourceType, typeof(TTarget)).ByName, fieldNames);
                planType = sourceType;
            }

            targets.Add(MapWithPlan<TTarget>(source, plan));
        }

        return targets;
    }

    /// <summary>Copies the named fields of <paramref name="source"/> into a new target.</summary>
    public TTarget Select<TSource, TTarget>(TSource source, string[] fieldNames)
        where TSource : notnull
        where TTarget : class, new()
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(fieldNames);
        var propertyMappings = GetOrCreatePropertyMappings(source.GetType(), typeof(TTarget)).ByName;

        var target = ObjectFactory<TTarget>.Create();
        foreach (var fieldName in fieldNames)
        {
            if (fieldName is not null && propertyMappings.TryGetValue(fieldName, out var mapping))
                mapping.MapValue(source, target);
        }
        return target;
    }

    /// <summary>Copies the fields selected by <paramref name="fieldExpression"/> from every source into a new target.</summary>
    /// <exception cref="FormatException"><paramref name="fieldExpression"/> is malformed.</exception>
    public List<TTarget> SelectBatch<TSource, TTarget>(IReadOnlyCollection<TSource> sources, string fieldExpression)
        where TSource : notnull
        where TTarget : class, new()
    {
        ArgumentNullException.ThrowIfNull(sources);
        var scope = GetOrParseFields(fieldExpression).Root;

        List<TTarget> targets = new(sources.Count);
        Type? planType = null;
        ProjectionPlan? plan = null;
        foreach (var source in sources)
        {
            var sourceType = GetSourceType(source);
            if (sourceType != planType)
            {
                plan = GetProjectionPlan(scope, sourceType, typeof(TTarget));
                planType = sourceType;
            }

            var target = ObjectFactory<TTarget>.Create();
            Project(source, target, plan!);
            targets.Add(target);
        }

        return targets;
    }

    /// <summary>Copies the fields selected by <paramref name="fieldExpression"/> into a new target.</summary>
    /// <exception cref="FormatException"><paramref name="fieldExpression"/> is malformed.</exception>
    public TTarget Select<TSource, TTarget>(TSource source, string fieldExpression)
        where TSource : notnull
        where TTarget : class, new()
    {
        ArgumentNullException.ThrowIfNull(source);
        var scope = GetOrParseFields(fieldExpression).Root;

        var target = ObjectFactory<TTarget>.Create();
        Project(source, target, GetProjectionPlan(scope, source.GetType(), typeof(TTarget)));
        return target;
    }

    private ParsedFieldSelection GetOrParseFields(string expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        if (_parsedFieldsByExpression.TryGetValue(expression, out var cached))
            return cached;

        var parsed = new ParsedFieldSelection(expression, _options);

        // Reserve a slot first so concurrent callers cannot push the cache past its limit.
        if (Interlocked.Increment(ref _cachedExpressionSlots) > _options.MaxCachedExpressions)
        {
            Interlocked.Decrement(ref _cachedExpressionSlots);
            return parsed;
        }

        if (_parsedFieldsByExpression.TryAdd(expression, parsed))
            return parsed;

        Interlocked.Decrement(ref _cachedExpressionSlots);
        return _parsedFieldsByExpression[expression];
    }

    private static Type GetSourceType<TSource>(TSource source)
        => source?.GetType() ?? throw new ArgumentException("The source collection contains a null item.", "sources");

    private static PropertyMapping[] ResolveFieldNames(FrozenDictionary<string, PropertyMapping> propertyMappings, string[] fieldNames)
    {
        List<PropertyMapping> plan = new(fieldNames.Length);
        foreach (var fieldName in fieldNames)
        {
            if (fieldName is not null && propertyMappings.TryGetValue(fieldName, out var mapping))
                plan.Add(mapping);
        }
        return [.. plan];
    }

    private static TTarget MapWithPlan<TTarget>(object source, PropertyMapping[] plan)
        where TTarget : class, new()
    {
        var target = ObjectFactory<TTarget>.Create();
        foreach (var mapping in plan)
            mapping.MapValue(source, target);
        return target;
    }

    private static string? GetJsonPropertyName(PropertyInfo property)
        => property.GetCustomAttribute<JsonPropertyNameAttribute>(inherit: false)?.Name;
}
