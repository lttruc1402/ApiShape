using System.Linq.Expressions;

namespace ApiShape.Internal;

/// <summary>
/// Reads a run of consecutive plain fields of one source plan into a dictionary, in order (the order keys are added is
/// the order they are enumerated and serialized). Like <see cref="FlatCopier"/>, it compiles itself once it is hot.
/// </summary>
internal sealed class DictionaryLeafRun
{
    private static readonly MethodInfo SetItemMethod = typeof(Dictionary<string, object?>).GetProperty("Item")!.SetMethod!;

    private readonly PlannedSourceField[] _fields;
    private readonly Type _sourceType;
    private Action<Dictionary<string, object?>, object>? _compiled;
    private int _uses;

    public DictionaryLeafRun(PlannedSourceField[] fields, int start, int end, Type sourceType)
    {
        _fields = fields;
        Start = start;
        End = end;
        _sourceType = sourceType;
    }

    public int Start { get; }

    /// <summary>The index after the run's last field.</summary>
    public int End { get; }

    internal bool IsCompiled => _compiled is not null;

    public void Fill(Dictionary<string, object?> output, object source)
    {
        if (_compiled is { } compiled)
        {
            compiled(output, source);
            return;
        }

        for (var index = Start; index < End; index++)
        {
            ref readonly var field = ref _fields[index];
            output[field.Name] = field.Getter.Get(source);
        }

        if (FlatCopier.CanCompile && ++_uses == FlatCopier.CompileAfter)
            _compiled = Compile();
    }

    private Action<Dictionary<string, object?>, object> Compile()
    {
        var output = Expression.Parameter(typeof(Dictionary<string, object?>), "output");
        var source = Expression.Parameter(typeof(object), "source");
        var typedSource = Expression.Variable(_sourceType, "s");
        List<Expression> body = [Expression.Assign(typedSource, Expression.Convert(source, _sourceType))];

        for (var index = Start; index < End; index++)
        {
            ref readonly var field = ref _fields[index];
            // Boxed exactly as the getter boxes it: a nullable without a value becomes null.
            var value = Expression.Convert(Expression.Property(typedSource, field.Getter.Property), typeof(object));
            body.Add(Expression.Call(output, SetItemMethod, Expression.Constant(field.Name), value));
        }

        return Expression.Lambda<Action<Dictionary<string, object?>, object>>(Expression.Block([typedSource], body), output, source).Compile();
    }
}
