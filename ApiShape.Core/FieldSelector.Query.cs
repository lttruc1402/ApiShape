using System.Linq.Expressions;

namespace ApiShape;

public sealed partial class FieldSelector
{
    /// <summary>
    /// The selection as an expression for an <see cref="IQueryable{T}"/> provider, so that only the selected fields are read
    /// from the database: <c>query.Select(selector.CreateProjection&lt;Order, OrderDto&gt;("id,customer[name]"))</c>.
    /// Selects the same fields as <see cref="Select{TSource, TTarget}(TSource, string)"/>, by the declared types.
    /// </summary>
    /// <remarks>
    /// Meant for providers that handle collections being absent, such as EF Core; compiled and run on objects, it fails on
    /// null collections. Converters are delegate calls, which the provider must be able to run on the client.
    /// </remarks>
    /// <param name="fieldExpression">The fields to select, such as <c>id,customer[name]</c>; <c>|i</c> selects every field.</param>
    /// <exception cref="FormatException"><paramref name="fieldExpression"/> is malformed.</exception>
    /// <exception cref="NotSupportedException">All fields of a type that contains itself are selected.</exception>
    public Expression<Func<TSource, TTarget>> CreateProjection<TSource, TTarget>(string fieldExpression)
        where TSource : notnull
        where TTarget : class, new()
    {
        var scope = GetOrParseFields(fieldExpression).Root;
        return (Expression<Func<TSource, TTarget>>)new QueryProjectionBuilder(GetOrCreatePropertyMappings, _allFields, _options)
            .Build(typeof(TSource), typeof(TTarget), scope);
    }
}
