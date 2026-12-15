using System.Linq.Expressions;
using System.Runtime.CompilerServices;

namespace ApiShape.Internal;

/// <summary>
/// Copies the plain (non-nested) fields of one plan. It starts by calling each mapping; once the plan has proved hot, it
/// compiles them into one method that casts the source and target once and reads and writes the properties directly,
/// instead of two delegate calls, two casts and a virtual call per field.
/// </summary>
internal sealed class FlatCopier
{
    /// <summary>Plans used fewer times than this never pay for compiling (tens of microseconds and some memory each).</summary>
    internal const int CompileAfter = 32;

    private static readonly MethodInfo MapValueMethod = typeof(PropertyMapping).GetMethod(nameof(PropertyMapping.MapValue))!;

    private readonly PropertyMapping[] _mappings;
    private readonly Type _sourceType;
    private readonly Type _targetType;
    private Action<object, object>? _compiled;
    private int _uses;

    public FlatCopier(PropertyMapping[] mappings, Type sourceType, Type targetType)
    {
        _mappings = mappings;
        _sourceType = sourceType;
        _targetType = targetType;
    }

    internal bool IsCompiled => _compiled is not null;

    public void Copy(object source, object target)
    {
        if (_compiled is { } compiled)
        {
            compiled(source, target);
            return;
        }

        foreach (var mapping in _mappings)
            mapping.MapValue(source, target);

        // The count is not exact under concurrency; it only has to cross the threshold once. Without a JIT,
        // compiled expressions would be interpreted, which is slower than calling the mappings.
        if (_mappings.Length > 0 && RuntimeFeature.IsDynamicCodeCompiled && ++_uses == CompileAfter)
            _compiled = Compile();
    }

    private Action<object, object> Compile()
    {
        var source = Expression.Parameter(typeof(object), "source");
        var target = Expression.Parameter(typeof(object), "target");
        var typedSource = Expression.Variable(_sourceType, "s");
        var typedTarget = Expression.Variable(_targetType, "t");

        List<Expression> body = new(_mappings.Length + 2)
        {
            Expression.Assign(typedSource, Expression.Convert(source, _sourceType)),
            Expression.Assign(typedTarget, Expression.Convert(target, _targetType)),
        };
        foreach (var mapping in _mappings)
            body.Add(CompileMapping(mapping, source, target, typedSource, typedTarget));

        return Expression.Lambda<Action<object, object>>(Expression.Block([typedSource, typedTarget], body), source, target).Compile();
    }

    /// <summary>The same assignment the mapping's <see cref="PropertyMapping.MapValue"/> performs.</summary>
    private static Expression CompileMapping(PropertyMapping mapping, ParameterExpression source, ParameterExpression target,
        ParameterExpression typedSource, ParameterExpression typedTarget)
    {
        if (ReadMappedValue(mapping, typedSource) is { } value)
            return Expression.Assign(Expression.Property(typedTarget, mapping.TargetSetter.Property), value);

        // Converters and boxed mappings keep their own rules for nulls and conversions.
        return Expression.Call(Expression.Constant(mapping), MapValueMethod, source, target);
    }

    /// <summary>
    /// The value a typed copy mapping stores, typed as the target property, read from <paramref name="typedSource"/>;
    /// null for mappings whose rules are not reproduced here (converters, boxed values).
    /// </summary>
    internal static Expression? ReadMappedValue(PropertyMapping mapping, Expression typedSource)
    {
        var kind = mapping.GetType() is { IsGenericType: true } type ? type.GetGenericTypeDefinition() : null;
        var sourceProperty = mapping.SourceGetter.Property;
        var targetType = mapping.TargetSetter.Property.PropertyType;

        if (kind == typeof(DirectPropertyMapping<,,>))
            return Expression.Property(typedSource, sourceProperty);
        if (kind == typeof(ReferencePropertyMapping<,,,>) || kind == typeof(NullableWrapPropertyMapping<,,>))
            return Expression.Convert(Expression.Property(typedSource, sourceProperty), targetType);
        if (kind == typeof(NullableUnwrapPropertyMapping<,,>))
            return Expression.Call(Expression.Property(typedSource, sourceProperty),
                sourceProperty.PropertyType.GetMethod(nameof(Nullable<int>.GetValueOrDefault), Type.EmptyTypes)!);
        return null;
    }

    /// <summary>Whether plans should start compiling: only with a JIT, where compiled expressions run as native code.</summary>
    internal static bool CanCompile => RuntimeFeature.IsDynamicCodeCompiled;
}
