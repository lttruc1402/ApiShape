using System.Linq.Expressions;
using System.Runtime.CompilerServices;

namespace ApiShape.Internal;

/// <summary>Reads the value a mapping stores, typed as the target property, without boxing it.</summary>
internal interface ITypedValueReader<out TValue>
{
    TValue ReadValue(object source);
}

/// <summary>A converter registered through <see cref="FieldSelectorOptions.AddConverter{TSource, TTarget}"/>, kept typed.</summary>
internal sealed class TypedConverter<TSource, TTarget>(Func<TSource, TTarget?> converter)
{
    public readonly Func<TSource, TTarget?> Typed = converter;

    public object? Convert(object value) => Typed((TSource)value);
}

/// <summary>Copies one property from a source object to a target object.</summary>
internal abstract class PropertyMapping
{
    public readonly IPropertyGetter SourceGetter;
    public readonly IPropertySetter TargetSetter;

    public readonly CollectionProjection? CollectionProjection;
    public readonly CollectionProjection? ImplicitCollectionProjection;

    /// <summary>Creates the target value for a nested selection (e.g. <c>Address[City]</c>); null when the target type cannot be built.</summary>
    public readonly Func<object>? CreateNestedTarget;

    /// <summary>The value is an object of another type that is projected with all of its fields when selected as a whole.</summary>
    public readonly bool ProjectsWholeObject;

    protected PropertyMapping(IPropertyGetter sourceGetter, IPropertySetter targetSetter,
        CollectionProjection? collectionProjection, bool projectCollectionByDefault, Func<object>? createNestedTarget,
        bool projectsWholeObject = false)
    {
        ProjectsWholeObject = projectsWholeObject;
        SourceGetter = sourceGetter;
        TargetSetter = targetSetter;
        CollectionProjection = collectionProjection;
        ImplicitCollectionProjection = projectCollectionByDefault ? collectionProjection : null;
        CreateNestedTarget = createNestedTarget;
    }

    /// <summary>Whether the target can be built from a nested field selection.</summary>
    public bool SupportsNestedSelection => CollectionProjection is not null || CreateNestedTarget is not null;

    public abstract void MapValue(object source, object target);

    /// <summary>False when the value is only reachable through a nested selection, so copying it does nothing.</summary>
    public abstract bool CanCopyValue { get; }

    /// <summary>The value <see cref="MapValue"/> would hand to the target setter, converted but not yet stored.</summary>
    public abstract object? ReadMappedValue(object source);

    /// <summary>Picks the cheapest mapping that is correct for the property types.</summary>
    public static PropertyMapping Create(IPropertyGetter getter, IPropertySetter setter, Func<object, object?>? converter,
        CollectionProjection? collectionProjection, bool projectCollectionByDefault, bool canCopyValue, Func<object>? createNestedTarget,
        bool projectsWholeObject)
    {
        var sourceType = getter.Property.PropertyType;
        var targetType = setter.Property.PropertyType;
        Type? mappingType = null;

        var sourceDeclaringType = getter.GetType().GenericTypeArguments[0];
        var targetDeclaringType = setter.GetType().GenericTypeArguments[0];
        object? typedConverter = null;

        if (converter is null && canCopyValue)
        {
            if (sourceType == targetType)
                mappingType = typeof(DirectPropertyMapping<,,>).MakeGenericType(sourceDeclaringType, targetDeclaringType, sourceType);
            else if (!sourceType.IsValueType && targetType.IsAssignableFrom(sourceType))
                mappingType = typeof(ReferencePropertyMapping<,,,>).MakeGenericType(sourceDeclaringType, targetDeclaringType, sourceType, targetType);
            else if (Nullable.GetUnderlyingType(targetType) == sourceType)
                mappingType = typeof(NullableWrapPropertyMapping<,,>).MakeGenericType(sourceDeclaringType, targetDeclaringType, sourceType);
            else if (Nullable.GetUnderlyingType(sourceType) == targetType)
                mappingType = typeof(NullableUnwrapPropertyMapping<,,>).MakeGenericType(sourceDeclaringType, targetDeclaringType, targetType);
        }
        else if (converter?.Target is { } target && target.GetType() is { IsGenericType: true } converterType
            && converterType.GetGenericTypeDefinition() == typeof(TypedConverter<,>)
            && converterType.GenericTypeArguments[0] == sourceType && converterType.GenericTypeArguments[1] == targetType)
        {
            mappingType = typeof(ConvertedPropertyMapping<,,,>).MakeGenericType(sourceDeclaringType, targetDeclaringType, sourceType, targetType);
            typedConverter = converterType.GetField(nameof(TypedConverter<object, object>.Typed))!.GetValue(target);
        }

        if (mappingType is null)
            return new BoxedPropertyMapping(getter, setter, converter, collectionProjection, projectCollectionByDefault, canCopyValue,
                createNestedTarget, projectsWholeObject);

        object?[] arguments = typedConverter is null
            ? [getter, setter, collectionProjection, projectCollectionByDefault, createNestedTarget]
            : [getter, setter, typedConverter, collectionProjection, projectCollectionByDefault, createNestedTarget];
        return (PropertyMapping)Activator.CreateInstance(mappingType, arguments)!;
    }
}

/// <summary>Source and target properties have the same type: the value never leaves its static type.</summary>
internal sealed class DirectPropertyMapping<TSource, TTarget, TValue> : PropertyMapping, ITypedValueReader<TValue>
    where TTarget : class
{
    private readonly PropertyGetter<TSource, TValue> _getter;
    private readonly PropertySetter<TTarget, TValue> _setter;

    public DirectPropertyMapping(PropertyGetter<TSource, TValue> getter, PropertySetter<TTarget, TValue> setter,
        CollectionProjection? collectionProjection, bool projectCollectionByDefault, Func<object>? createNestedTarget)
        : base(getter, setter, collectionProjection, projectCollectionByDefault, createNestedTarget)
    {
        _getter = getter;
        _setter = setter;
    }

    public override bool CanCopyValue => true;

    public TValue ReadValue(object source) => _getter.GetValue(source);

    public override object? ReadMappedValue(object source) => _getter.GetValue(source);

    public override void MapValue(object source, object target) => _setter.SetValue(target, _getter.GetValue(source));
}

/// <summary>A value copied into the nullable form of its type (<c>int</c> to <c>int?</c>).</summary>
internal sealed class NullableWrapPropertyMapping<TSource, TTarget, TValue> : PropertyMapping, ITypedValueReader<TValue?>
    where TTarget : class
    where TValue : struct
{
    private readonly PropertyGetter<TSource, TValue> _getter;
    private readonly PropertySetter<TTarget, TValue?> _setter;

    public NullableWrapPropertyMapping(PropertyGetter<TSource, TValue> getter, PropertySetter<TTarget, TValue?> setter,
        CollectionProjection? collectionProjection, bool projectCollectionByDefault, Func<object>? createNestedTarget)
        : base(getter, setter, collectionProjection, projectCollectionByDefault, createNestedTarget)
    {
        _getter = getter;
        _setter = setter;
    }

    public override bool CanCopyValue => true;

    public TValue? ReadValue(object source) => _getter.GetValue(source);

    public override object? ReadMappedValue(object source) => _getter.GetValue(source);

    public override void MapValue(object source, object target) => _setter.SetValue(target, _getter.GetValue(source));
}

/// <summary>A nullable value copied into its underlying type (<c>int?</c> to <c>int</c>); null becomes the default.</summary>
internal sealed class NullableUnwrapPropertyMapping<TSource, TTarget, TValue> : PropertyMapping, ITypedValueReader<TValue>
    where TTarget : class
    where TValue : struct
{
    private readonly PropertyGetter<TSource, TValue?> _getter;
    private readonly PropertySetter<TTarget, TValue> _setter;

    public NullableUnwrapPropertyMapping(PropertyGetter<TSource, TValue?> getter, PropertySetter<TTarget, TValue> setter,
        CollectionProjection? collectionProjection, bool projectCollectionByDefault, Func<object>? createNestedTarget)
        : base(getter, setter, collectionProjection, projectCollectionByDefault, createNestedTarget)
    {
        _getter = getter;
        _setter = setter;
    }

    public override bool CanCopyValue => true;

    public TValue ReadValue(object source) => _getter.GetValue(source).GetValueOrDefault();

    public override object? ReadMappedValue(object source) => ReadValue(source);

    public override void MapValue(object source, object target) => _setter.SetValue(target, ReadValue(source));
}

/// <summary>A value passed through a converter registered with <see cref="FieldSelectorOptions.AddConverter{TSource, TTarget}"/>.</summary>
internal sealed class ConvertedPropertyMapping<TSource, TTarget, TSourceValue, TTargetValue> : PropertyMapping, ITypedValueReader<TTargetValue>
    where TTarget : class
{
    private readonly PropertyGetter<TSource, TSourceValue> _getter;
    private readonly PropertySetter<TTarget, TTargetValue> _setter;
    private readonly Func<TSourceValue, TTargetValue?> _converter;

    public ConvertedPropertyMapping(PropertyGetter<TSource, TSourceValue> getter, PropertySetter<TTarget, TTargetValue> setter,
        Func<TSourceValue, TTargetValue?> converter, CollectionProjection? collectionProjection, bool projectCollectionByDefault,
        Func<object>? createNestedTarget)
        : base(getter, setter, collectionProjection, projectCollectionByDefault, createNestedTarget)
    {
        _getter = getter;
        _setter = setter;
        _converter = converter;
    }

    public override bool CanCopyValue => true;

    // Null source values skip the converter and store the target's default, as the boxed path always has.
    public TTargetValue ReadValue(object source) => _getter.GetValue(source) is { } value ? _converter(value)! : default!;

    public override object? ReadMappedValue(object source) => ReadValue(source);

    public override void MapValue(object source, object target) => _setter.SetValue(target, ReadValue(source));
}

/// <summary>A reference-typed source value assigned to a wider target type (e.g. a derived class to its base).</summary>
internal sealed class ReferencePropertyMapping<TSource, TTarget, TSourceValue, TTargetValue> : PropertyMapping, ITypedValueReader<TTargetValue>
    where TTarget : class
{
    private readonly PropertyGetter<TSource, TSourceValue> _getter;
    private readonly PropertySetter<TTarget, TTargetValue> _setter;

    public ReferencePropertyMapping(PropertyGetter<TSource, TSourceValue> getter, PropertySetter<TTarget, TTargetValue> setter,
        CollectionProjection? collectionProjection, bool projectCollectionByDefault, Func<object>? createNestedTarget)
        : base(getter, setter, collectionProjection, projectCollectionByDefault, createNestedTarget)
    {
        _getter = getter;
        _setter = setter;
    }

    public override bool CanCopyValue => true;

    // TSourceValue is a reference type assignable to TTargetValue, so the cast through object never boxes.
    public TTargetValue ReadValue(object source) => (TTargetValue)(object?)_getter.GetValue(source)!;

    public override object? ReadMappedValue(object source) => _getter.GetValue(source);

    public override void MapValue(object source, object target) => _setter.SetValue(target, ReadValue(source));
}

/// <summary>Converted, nullable-unwrapped or otherwise boxed values, and properties that only map through a nested selection.</summary>
internal sealed class BoxedPropertyMapping : PropertyMapping
{
    private readonly Func<object, object?>? _converter;
    private readonly bool _canCopyValue;

    public BoxedPropertyMapping(IPropertyGetter getter, IPropertySetter setter, Func<object, object?>? converter,
        CollectionProjection? collectionProjection, bool projectCollectionByDefault, bool canCopyValue, Func<object>? createNestedTarget,
        bool projectsWholeObject)
        : base(getter, setter, collectionProjection, projectCollectionByDefault, createNestedTarget, projectsWholeObject)
    {
        _converter = converter;
        _canCopyValue = canCopyValue;
    }

    public override bool CanCopyValue => _canCopyValue;

    public override object? ReadMappedValue(object source)
    {
        var sourceValue = SourceGetter.Get(source);
        return _converter is null || sourceValue is null ? sourceValue : _converter(sourceValue);
    }

    public override void MapValue(object source, object target)
    {
        // Types that only map through a nested selection are left untouched when selected as a whole.
        if (!_canCopyValue)
            return;

        TargetSetter.Set(target, ReadMappedValue(source));
    }
}

internal static class ObjectFactory
{
    private static readonly MethodInfo CreateMethod = typeof(ObjectFactory).GetMethod(nameof(Create), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly ConcurrentDictionary<Type, Func<object>> Factories = new();

    /// <summary>A constructor call without reflection per instance; <paramref name="type"/> must have a public parameterless constructor.</summary>
    public static Func<object> For(Type type) => Factories.GetOrAdd(type, static type =>
        // 'new T()' in shared generic code goes through a runtime helper (~10 ns); a compiled constructor call is a
        // fraction of that. Without a JIT, compiled expressions would be interpreted, so 'new T()' stays.
        RuntimeFeature.IsDynamicCodeCompiled
            ? Expression.Lambda<Func<object>>(Expression.New(type)).Compile()
            : CreateMethod.MakeGenericMethod(type).CreateDelegate<Func<object>>());

    private static object Create<T>() where T : class, new() => new T();
}

/// <summary>The typed form of <see cref="ObjectFactory"/>, for callers that know the type at compile time.</summary>
internal static class ObjectFactory<T>
    where T : class, new()
{
    public static readonly Func<T> Create = RuntimeFeature.IsDynamicCodeCompiled
        ? Expression.Lambda<Func<T>>(Expression.New(typeof(T))).Compile()
        : static () => new T();
}
