namespace ApiShape;

/// <summary>
/// Settings for an <see cref="FieldSelector"/>. The selector copies them when it is created,
/// so changing an options instance afterwards does not affect selectors already built from it.
/// </summary>
public sealed class FieldSelectorOptions
{
    /// <summary>The default for <see cref="MaxCachedExpressions"/>.</summary>
    public const int DefaultMaxCachedExpressions = 1024;

    /// <summary>Separates fields at the same level. Default <c>,</c>.</summary>
    public char FieldSeparator { get; set; } = ',';

    /// <summary>Opens the nested fields of the preceding field. Default <c>[</c>.</summary>
    public char NestedFieldStartDelimiter { get; set; } = '[';

    /// <summary>Closes a nested field list. Default <c>]</c>.</summary>
    public char NestedFieldEndDelimiter { get; set; } = ']';

    /// <summary>Maps a CLR property name to the field name used in expressions. Defaults to the name unchanged.</summary>
    public Func<string, string>? PropertyNamingPolicy { get; set; }

    /// <summary>
    /// How many distinct field expressions a selector keeps parsed. Past the limit, a new expression replaces one that has
    /// not been used recently, so untrusted input (e.g. a query string) cannot grow memory without bound. Zero disables
    /// the cache.
    /// </summary>
    public int MaxCachedExpressions { get; set; } = DefaultMaxCachedExpressions;

    /// <summary>The default for <see cref="MaxDepth"/>, matching System.Text.Json.</summary>
    public const int DefaultMaxDepth = 64;

    /// <summary>
    /// How deep a selection may follow nested objects and collection elements before failing.
    /// Guards against very deep or hostile object graphs; the walk itself never uses the call stack.
    /// </summary>
    public int MaxDepth { get; set; } = DefaultMaxDepth;

    /// <summary>
    /// When <see langword="false"/> (the default), a collection property is assigned as is if the target property type accepts it,
    /// so the target shares the source collection. When <see langword="true"/>, such collections are copied into new instances.
    /// Collections whose types differ are always converted.
    /// </summary>
    public bool CopyCollections { get; set; }

    /// <summary>Converters applied when a source property type differs from the target property type.</summary>
    public Dictionary<TypeConversionKey, Func<object, object?>> TypeConverters { get; set; } = [];

    /// <summary>Registers a converter from <typeparamref name="TSource"/> to <typeparamref name="TTarget"/> for selectors built from these options.</summary>
    public FieldSelectorOptions AddConverter<TSource, TTarget>(Func<TSource, TTarget?> converter)
    {
        ArgumentNullException.ThrowIfNull(converter);
        // The typed converter stays reachable through the delegate's target, so mappings can call it without boxing.
        TypeConverters[new TypeConversionKey(typeof(TSource), typeof(TTarget))] = new TypedConverter<TSource, TTarget>(converter).Convert;
        return this;
    }

    internal FieldSelectorOptions Snapshot()
    {
        if (FieldSeparator == NestedFieldStartDelimiter || FieldSeparator == NestedFieldEndDelimiter
            || NestedFieldStartDelimiter == NestedFieldEndDelimiter)
            throw new ArgumentException("The field separator and nested field delimiters must be different characters.");

        ValidateDelimiter(FieldSeparator, nameof(FieldSeparator));
        ValidateDelimiter(NestedFieldStartDelimiter, nameof(NestedFieldStartDelimiter));
        ValidateDelimiter(NestedFieldEndDelimiter, nameof(NestedFieldEndDelimiter));
        ArgumentOutOfRangeException.ThrowIfNegative(MaxCachedExpressions);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxDepth);
        ArgumentNullException.ThrowIfNull(TypeConverters);

        return new FieldSelectorOptions
        {
            FieldSeparator = FieldSeparator,
            NestedFieldStartDelimiter = NestedFieldStartDelimiter,
            NestedFieldEndDelimiter = NestedFieldEndDelimiter,
            PropertyNamingPolicy = PropertyNamingPolicy,
            MaxCachedExpressions = MaxCachedExpressions,
            CopyCollections = CopyCollections,
            MaxDepth = MaxDepth,
            TypeConverters = new Dictionary<TypeConversionKey, Func<object, object?>>(TypeConverters),
        };
    }

    private static void ValidateDelimiter(char delimiter, string name)
    {
        if (char.IsWhiteSpace(delimiter) || delimiter == ParsedFieldSelection.SuffixSeparator)
            throw new ArgumentException($"'{delimiter}' cannot be used as a delimiter.", name);
    }
}
