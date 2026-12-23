using ApiShape;
#if !NET10_0_OR_GREATER
using ApiShape.EntityFrameworkCore;
#endif

namespace Microsoft.EntityFrameworkCore;

/// <summary>Field selection inside EF Core queries.</summary>
public static class ApiShapeQueryableExtensions
{
    /// <summary>
    /// Projects the query to <typeparamref name="TTarget"/> with only the fields named in <paramref name="fieldExpression"/>
    /// set, reading only their columns and joining only the tables they need. Filter, sort and page before calling it.
    /// </summary>
    /// <typeparam name="TSource">The entity type.</typeparam>
    /// <typeparam name="TTarget">The DTO type; only its properties can be selected.</typeparam>
    /// <param name="query">The query to project.</param>
    /// <param name="selector">The selector whose naming policy and converters apply; in ASP.NET Core, <c>ApiShaper.Selector</c>.</param>
    /// <param name="fieldExpression">The fields to read, such as <c>id,customer[name]</c>; <c>|i</c> reads every DTO field.</param>
    /// <remarks>
    /// Converters run on the client, after their column is read. A property EF Core does not map (one computed in C#) makes
    /// it read the whole entity. Several collections in one selection are joined; add <c>AsSplitQuery()</c> to avoid that.
    /// As in any EF Core query, the items of a collection come in no particular order.
    /// </remarks>
    /// <exception cref="FormatException"><paramref name="fieldExpression"/> is malformed.</exception>
    /// <exception cref="NotSupportedException">All fields of a DTO that contains itself are selected.</exception>
    public static IQueryable<TTarget> SelectFields<TSource, TTarget>(this IQueryable<TSource> query, FieldSelector selector, string fieldExpression)
        where TSource : class
        where TTarget : class, new()
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(selector);
        var projection = selector.CreateProjection<TSource, TTarget>(fieldExpression);
#if !NET10_0_OR_GREATER
        projection = ComplexTypeReader.Rewrite(projection, query);
#endif
        return query.Select(projection);
    }
}
