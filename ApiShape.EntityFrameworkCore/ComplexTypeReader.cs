#if !NET10_0_OR_GREATER
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Query;

namespace ApiShape.EntityFrameworkCore;

/// <summary>
/// EF Core 8 and 9 read the whole entity for <c>o.Period.To</c> or <c>o.Period == null</c> when <c>Period</c> is a complex
/// type, but only the column for <c>EF.Property(o.Period, "To")</c>. This rewrites a projection to the latter, and drops
/// the null checks: complex properties are always required in those versions. EF Core 10 needs none of it.
/// </summary>
internal sealed class ComplexTypeReader : ExpressionVisitor
{
    private static readonly ConditionalWeakTable<IReadOnlyModel, ComplexTypeReader> Readers = new();
    private readonly HashSet<(Type?, string)> _complexProperties = [];
    private readonly HashSet<(Type?, string)> _columns = [];

    private ComplexTypeReader(IReadOnlyModel model)
    {
        Queue<IReadOnlyTypeBase> pending = new(model.GetEntityTypes());
        while (pending.TryDequeue(out var type))
        {
            foreach (var complex in type.GetComplexProperties())
            {
                _complexProperties.Add((complex.PropertyInfo?.DeclaringType, complex.Name));
                foreach (var property in complex.ComplexType.GetProperties())
                    _columns.Add((property.PropertyInfo?.DeclaringType, property.Name));
                pending.Enqueue(complex.ComplexType);
            }
        }
    }

    public static Expression<TDelegate> Rewrite<TDelegate>(Expression<TDelegate> projection, IQueryable query)
    {
        var finder = new ModelFinder();
        finder.Visit(query.Expression);
        if (finder.Model is not { } model)
            return projection;

        var reader = Readers.GetValue(model, static model => new ComplexTypeReader(model));
        return reader._complexProperties.Count == 0 ? projection : reader.VisitAndConvert(projection, nameof(Rewrite));
    }

    protected override Expression VisitConditional(ConditionalExpression node)
        => node.Test is BinaryExpression { NodeType: ExpressionType.Equal } test && IsComplexProperty(test.Left)
            && test.Right is ConstantExpression { Value: null } && node.IfTrue is ConstantExpression { Value: null }
                ? Visit(node.IfFalse)
                : base.VisitConditional(node);

    protected override Expression VisitMember(MemberExpression node)
        => IsComplexProperty(node.Expression) && _columns.Contains((node.Member.DeclaringType, node.Member.Name))
            ? Expression.Call(typeof(EF), nameof(EF.Property), [node.Type], Visit(node.Expression)!, Expression.Constant(node.Member.Name))
            : base.VisitMember(node);

    private bool IsComplexProperty(Expression? expression)
        => expression is MemberExpression { Member: var member } && _complexProperties.Contains((member.DeclaringType, member.Name));

    private sealed class ModelFinder : ExpressionVisitor
    {
        public IReadOnlyModel? Model { get; private set; }

        public override Expression? Visit(Expression? node) => Model is null ? base.Visit(node) : node;

        protected override Expression VisitExtension(Expression node)
        {
            if (node is not EntityQueryRootExpression root)
                return base.VisitExtension(node);

            Model = root.EntityType.Model;
            return node;
        }
    }
}
#endif
