using System.Collections;

namespace ApiShape.Internal;

internal sealed class CollectionProjection(
    Type targetElementType,
    Func<int, IList> createBuffer,
    Func<object, object?> materialize,
    Func<object> createElement)
{
    /// <summary>Creates an empty target element without reflection.</summary>
    public Func<object> CreateElement { get; } = createElement;

    public Type TargetElementType { get; } = targetElementType;

    public IList CreateBuffer(int capacity) => createBuffer(capacity);

    public object? Materialize(IList buffer) => materialize(buffer);
}
