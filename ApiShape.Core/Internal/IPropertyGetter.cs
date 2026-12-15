namespace ApiShape.Internal;
internal interface IPropertyGetter: IPropertyAccessor
{
    object? Get(object target);
}
