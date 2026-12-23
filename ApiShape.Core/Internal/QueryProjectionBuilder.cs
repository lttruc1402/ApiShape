using System.Linq.Expressions;

namespace ApiShape.Internal;

/// <summary>
/// Builds the <c>source => new Target { ... }</c> expression of a selection, for query providers to translate. Only
/// constructs EF Core translates are used; conversions a database cannot run are delegate calls, which EF Core evaluates
/// on the client after reading just the columns they need.
/// </summary>
internal sealed class QueryProjectionBuilder(
    Func<Type, Type, NamedTable<PropertyMapping>> getMappings, SelectionScope allFields, FieldSelectorOptions options)
{
    // Whole objects being expanded, outermost first: a query has no data to stop at, so a type that contains itself never ends.
    private readonly HashSet<(Type Source, Type Target)> _expanding = [];

    public LambdaExpression Build(Type sourceType, Type targetType, SelectionScope scope)
    {
        var source = Expression.Parameter(sourceType, "source");
        return Expression.Lambda(CreateObject(source, targetType, scope, depth: 0), source);
    }

    private Expression CreateObject(Expression source, Type targetType, SelectionScope scope, int depth)
    {
        if (depth > options.MaxDepth)
            throw new InvalidOperationException($"The selection is nested deeper than the maximum depth of {options.MaxDepth}. Raise {nameof(FieldSelectorOptions)}.{nameof(FieldSelectorOptions.MaxDepth)} if this is intended.");

        var whole = ReferenceEquals(scope, allFields);
        if (whole && !_expanding.Add((source.Type, targetType)))
        {
            throw new NotSupportedException(
                $"'{targetType}' contains itself, so selecting all of its fields in a query never ends. List the fields to select, as in \"parent[id,name]\", or exclude the recursive one.");
        }

        List<MemberBinding> bindings = [];
        foreach (var (mapping, children) in scope.Resolve(getMappings(source.Type, targetType)))
        {
            var target = mapping.TargetSetter.Property;
            if (ReadValue(Expression.Property(source, mapping.SourceGetter.Property), target.PropertyType, mapping, children, depth) is { } value)
                bindings.Add(Expression.Bind(target, value));
        }

        if (whole)
            _expanding.Remove((source.Type, targetType));
        return Expression.MemberInit(Expression.New(targetType), bindings);
    }

    /// <summary>The value to store, following the same rules as the in-memory projection; null when there is nothing to copy.</summary>
    private Expression? ReadValue(MemberExpression value, Type targetType, PropertyMapping mapping, SelectionScope? children, int depth)
    {
        if (children is not null && mapping.SupportsNestedSelection)
        {
            return mapping.CollectionProjection is { } nested
                ? CreateCollection(value, targetType, nested, children, depth)
                : CreateNested(value, targetType, children, depth);
        }

        if (options.TypeConverters.TryGetValue(new TypeConversionKey(value.Type, targetType), out var converter))
            return Convert(value, targetType, converter);
        if (value.Type == targetType)
            return value;
        if (targetType.IsAssignableFrom(value.Type))
            return Expression.Convert(value, targetType);
        if (mapping.ImplicitCollectionProjection is { } implicitProjection)
            return CreateCollection(value, targetType, implicitProjection, allFields, depth);
        if (mapping.ProjectsWholeObject)
            return CreateNested(value, targetType, allFields, depth);
        if (Nullable.GetUnderlyingType(value.Type) == targetType)
            return Expression.Coalesce(value, Expression.Default(targetType));
        // The same elements in another kind of collection.
        return CollectionConverterFactory.TryCreate(value.Type, targetType, out var toCollection) ? Convert(value, targetType, toCollection) : null;
    }

    private Expression CreateNested(Expression value, Type targetType, SelectionScope scope, int depth)
    {
        if (Nullable.GetUnderlyingType(value.Type) is not null)
        {
            return Expression.Condition(Expression.Property(value, "HasValue"),
                CreateObject(Expression.Property(value, "Value"), targetType, scope, depth + 1), Expression.Constant(null, targetType));
        }

        var created = CreateObject(value, targetType, scope, depth + 1);
        return value.Type.IsValueType
            ? created
            : Expression.Condition(Expression.Equal(value, Expression.Constant(null, value.Type)), Expression.Constant(null, targetType), created);
    }

    private Expression CreateCollection(Expression value, Type targetType, CollectionProjection projection, SelectionScope scope, int depth)
    {
        var item = Expression.Parameter(CollectionConverterFactory.GetEnumerableElementType(value.Type)!, "item");
        var elementType = projection.TargetElementType;
        var items = Expression.Call(typeof(Enumerable), nameof(Enumerable.Select), [item.Type, elementType],
            value, Expression.Lambda(CreateObject(item, elementType, scope, depth + 1), item));

        if (targetType.IsSZArray)
            return Expression.Call(typeof(Enumerable), nameof(Enumerable.ToArray), [elementType], items);

        var list = Expression.Call(typeof(Enumerable), nameof(Enumerable.ToList), [elementType], items);
        if (list.Type == targetType)
            return list;
        return targetType.IsAssignableFrom(list.Type)
            ? Expression.Convert(list, targetType)
            : Convert(list, targetType, buffer => projection.Materialize((System.Collections.IList)buffer));
    }

    /// <summary>Calls <paramref name="converter"/> through a field, as a lambda's captured variable: EF Core refuses delegates (and targets) that are plain constants.</summary>
    private static Expression Convert(Expression value, Type targetType, Func<object, object?> converter)
    {
        var closure = Activator.CreateInstance(typeof(ConverterClosure<>).MakeGenericType(targetType), converter)!;
        // Passed as object: EF Core reads non-nullable columns as nullable ones, which a typed parameter would reject.
        return Expression.Invoke(Expression.Field(Expression.Constant(closure), nameof(ConverterClosure<object>.Convert)),
            Expression.Convert(value, typeof(object)));
    }

    private sealed class ConverterClosure<TResult>
    {
        public readonly Func<object?, TResult?> Convert;

        // Null skips the converter and stores the default, as in memory.
        public ConverterClosure(Func<object, object?> converter)
            => Convert = value => value is not null && converter(value) is { } result ? (TResult)result : default;
    }
}
