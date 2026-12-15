namespace ApiShape.Internal;
internal interface IPropertySetter: IPropertyAccessor
{
    void Set(object target, object? value);
}
