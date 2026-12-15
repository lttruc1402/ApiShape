using System.Runtime.CompilerServices;

namespace ApiShape.Internal;

internal sealed class PropertySetter<TDeclaringType, TProperty> : IPropertySetter
    where TDeclaringType : class
{
    private readonly Action<TDeclaringType, TProperty> _setter;

    public PropertySetter(PropertyInfo property)
    {
        ArgumentNullException.ThrowIfNull(property);
        var setterMethod = property.SetMethod ?? throw new InvalidOperationException($"Property '{property.Name}' has no set accessor.");
        Property = property;
        _setter = setterMethod.CreateDelegate<Action<TDeclaringType, TProperty>>();
    }

    public PropertyInfo Property { get; }

    /// <summary>Writes the value without boxing it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetValue(object target, TProperty value) => _setter((TDeclaringType)target, value);

    // A null source (e.g. int? -> int) leaves the default value instead of failing to unbox.
    public void Set(object target, object? value) => _setter((TDeclaringType)target, value is null ? default! : (TProperty)value);
}
