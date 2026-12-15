namespace ApiShape;
public sealed class TypeConversionKey : IEquatable<TypeConversionKey>
{
    public Type SourceType { get; }
    public Type TargetType { get; }
    private readonly int _hashCode;


    public TypeConversionKey(Type sourceType, Type targetType)
    {
        SourceType = sourceType;
        TargetType = targetType;
        _hashCode = HashCode.Combine(sourceType, targetType);
    }

    public bool Equals(TypeConversionKey? other)
    {
        if (other is null)
            return false;
        return SourceType == other.SourceType && TargetType == other.TargetType;
    }

    public override bool Equals([NotNullWhen(true)] object? obj)
    {
        return Equals(obj as TypeConversionKey);
    }

    public override int GetHashCode() => _hashCode;
}
