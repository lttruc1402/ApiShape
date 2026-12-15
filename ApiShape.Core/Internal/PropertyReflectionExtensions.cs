namespace ApiShape.Internal;
internal static class PropertyReflectionExtensions
{
    private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;

    internal static IPropertyGetter CreatePropertyGetter(this PropertyInfo property, Type inputType)
    {
        var getterType = typeof(PropertyGetter<,>).MakeGenericType(inputType, property.PropertyType);
        return (IPropertyGetter)Activator.CreateInstance(getterType, property)!;
    }

    /// <summary>Public, non-static, non-indexer properties with a public get accessor.</summary>
    internal static bool IsReadableProperty(this PropertyInfo property)
        => property.GetMethod is { IsPublic: true, IsStatic: false } && IsMappableShape(property);

    /// <summary>Public, non-static, non-indexer properties with a public set (or init) accessor.</summary>
    internal static bool IsWritableProperty(this PropertyInfo property)
        => property.SetMethod is { IsPublic: true, IsStatic: false } && IsMappableShape(property);

    private static bool IsMappableShape(PropertyInfo property)
    {
        var type = property.PropertyType;
        return property.GetIndexParameters().Length == 0
            && !type.IsByRef && !type.IsByRefLike && !type.IsPointer && !type.IsFunctionPointer
            && !type.ContainsGenericParameters;
    }

    public static FrozenDictionary<TKey, IPropertyGetter> GetPropertyGetters<TKey>(this Type type, Func<PropertyInfo, TKey> keySelector, IEqualityComparer<TKey>? comparer = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(type);

        var properties = type.GetProperties(PublicInstance);
        Dictionary<TKey, IPropertyGetter> getters = new(properties.Length, comparer);
        foreach (var property in properties)
        {
            if (property.IsReadableProperty())
                getters.TryAdd(keySelector(property), property.CreatePropertyGetter(type));
        }

        return getters.ToFrozenDictionary(comparer);
    }

    public static FrozenDictionary<TKey, IPropertySetter> GetPropertySetters<TKey>(this Type type, Func<PropertyInfo, TKey> keySelector, IEqualityComparer<TKey>? comparer = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(type);

        // Setting a property on a boxed struct would only change the box, so value types are never targets.
        if (type.IsValueType)
            return new Dictionary<TKey, IPropertySetter>(comparer).ToFrozenDictionary(comparer);

        var properties = type.GetProperties(PublicInstance);
        Dictionary<TKey, IPropertySetter> setters = new(properties.Length, comparer);
        var openSetterType = typeof(PropertySetter<,>);

        foreach (var property in properties)
        {
            if (!property.IsWritableProperty())
                continue;

            var setterType = openSetterType.MakeGenericType(type, property.PropertyType);
            setters.TryAdd(keySelector(property), (IPropertySetter)Activator.CreateInstance(setterType, property)!);
        }

        return setters.ToFrozenDictionary(comparer);
    }
}
