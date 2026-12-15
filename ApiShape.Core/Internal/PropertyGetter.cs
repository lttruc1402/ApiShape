using System.Runtime.CompilerServices;

namespace ApiShape.Internal;

internal sealed class PropertyGetter<TDeclaringType, TProperty> : IPropertyGetter
{
    private readonly Func<TDeclaringType, TProperty>? _classGetter;
    private readonly Func<object, TProperty>? _structGetter;

    public PropertyGetter(PropertyInfo property)
    {
        ArgumentNullException.ThrowIfNull(property);
        var getterMethod = property.GetMethod ?? throw new InvalidOperationException($"Property '{property.Name}' has no get accessor.");
        Property = property;

        if (typeof(TDeclaringType).IsValueType)
        {
            // Struct accessors take 'this' by reference, which an open Func<TDeclaringType, TProperty> cannot express.
            var readerType = typeof(StructPropertyReader<,>).MakeGenericType(typeof(TDeclaringType), typeof(TProperty));
            _structGetter = (Func<object, TProperty>)readerType.GetMethod(nameof(StructPropertyReader<int, int>.Create))!.Invoke(null, [getterMethod])!;
        }
        else
        {
            _classGetter = getterMethod.CreateDelegate<Func<TDeclaringType, TProperty>>();
        }
    }

    public PropertyInfo Property { get; }

    /// <summary>Reads the value without boxing it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TProperty GetValue(object target)
        => typeof(TDeclaringType).IsValueType ? _structGetter!(target) : _classGetter!((TDeclaringType)target);

    public object? Get(object target) => GetValue(target);
}

internal static class StructPropertyReader<TDeclaringType, TProperty> where TDeclaringType : struct
{
    private delegate TProperty RefGetter(ref TDeclaringType target);

    public static Func<object, TProperty> Create(MethodInfo getterMethod)
    {
        var getter = getterMethod.CreateDelegate<RefGetter>();
        return target => getter(ref Unsafe.Unbox<TDeclaringType>(target));
    }
}
