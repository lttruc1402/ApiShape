using System.Linq.Expressions;
using System.Text.Json;

namespace ApiShape.Internal.Json;

/// <summary>
/// Writes a run of consecutive plain fields of one JSON plan, in order. Like <see cref="FlatCopier"/>, it calls each leaf
/// writer until the run has proved hot, then compiles the run into one method that reads the properties directly and
/// writes name and value with one <see cref="Utf8JsonWriter"/> call each. Leaves whose output depends on more than a
/// primitive write (converters, custom ignore predicates, converted values) still go through their writer.
/// </summary>
internal sealed class JsonLeafRun
{
    private static readonly MethodInfo WriteFieldMethod = typeof(JsonLeafRun).GetMethod(nameof(WriteField), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private readonly JsonPlannedField[] _fields;
    private readonly Type _sourceType;
    private Action<Utf8JsonWriter, object>? _compiled;
    private int _uses;

    public JsonLeafRun(JsonPlannedField[] fields, int start, int end, Type sourceType)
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

    public void Write(Utf8JsonWriter writer, object source)
    {
        if (_compiled is { } compiled)
        {
            compiled(writer, source);
            return;
        }

        for (var index = Start; index < End; index++)
            WriteField(writer, source, index);

        if (FlatCopier.CanCompile && ++_uses == FlatCopier.CompileAfter)
            _compiled = Compile();
    }

    private void WriteField(Utf8JsonWriter writer, object source, int index)
    {
        ref readonly var field = ref _fields[index];
        field.Leaf!.Write(writer, source, in field);
    }

    private Action<Utf8JsonWriter, object> Compile()
    {
        var writer = Expression.Parameter(typeof(Utf8JsonWriter), "writer");
        var source = Expression.Parameter(typeof(object), "source");
        var typedSource = Expression.Variable(_sourceType, "s");
        List<ParameterExpression> variables = [typedSource];
        List<Expression> body = [Expression.Assign(typedSource, Expression.Convert(source, _sourceType))];

        for (var index = Start; index < End; index++)
        {
            ref readonly var field = ref _fields[index];
            if (TryCompileField(field, writer, typedSource) is { } compiled)
            {
                variables.Add(compiled.Value);
                body.Add(compiled.Body);
            }
            else
            {
                body.Add(Expression.Call(Expression.Constant(this), WriteFieldMethod, writer, source, Expression.Constant(index)));
            }
        }

        return Expression.Lambda<Action<Utf8JsonWriter, object>>(Expression.Block(variables, body), writer, source).Compile();
    }

    /// <summary>The leaf's ignore rule and primitive write, or null when the leaf writer must handle the field.</summary>
    private static (ParameterExpression Value, Expression Body)? TryCompileField(in JsonPlannedField field, ParameterExpression writer,
        ParameterExpression typedSource)
    {
        var leaf = field.Leaf!;
        var valueType = leaf.ValueType;
        if (!leaf.WritesPrimitivesDirectly || field.IgnoreMode == JsonIgnoreMode.Custom
            || GetPrimitiveWriter(Nullable.GetUnderlyingType(valueType) ?? valueType) is null
            || FlatCopier.ReadMappedValue(field.Mapping, typedSource) is not { } read)
            return null;

        var value = Expression.Variable(valueType, "value");
        var name = Expression.Constant(field.Name);
        Expression write = WriteValue(writer, name, value, valueType);
        Expression? skip = field.IgnoreMode switch
        {
            JsonIgnoreMode.WhenNull when Nullable.GetUnderlyingType(valueType) is not null => Expression.Not(Expression.Property(value, "HasValue")),
            JsonIgnoreMode.WhenNull when !valueType.IsValueType => Expression.ReferenceEqual(value, Expression.Constant(null, valueType)),
            // Exactly the comparison the leaf writer makes, so edge values (NaN, offsets) behave the same.
            JsonIgnoreMode.WhenDefault => Expression.Call(
                Expression.Constant(typeof(EqualityComparer<>).MakeGenericType(valueType).GetProperty(nameof(EqualityComparer<int>.Default))!.GetValue(null)),
                typeof(EqualityComparer<>).MakeGenericType(valueType).GetMethod(nameof(EqualityComparer<int>.Equals), [valueType, valueType])!,
                value, Expression.Default(valueType)),
            _ => null,
        };
        if (skip is not null)
            write = Expression.IfThen(Expression.Not(skip), write);

        return (value, Expression.Block(Expression.Assign(value, read), write));
    }

    /// <summary>Writes the name and the value with the same <see cref="Utf8JsonWriter"/> method the leaf writer uses.</summary>
    private static Expression WriteValue(ParameterExpression writer, ConstantExpression name, ParameterExpression value, Type valueType)
    {
        var writeNull = Expression.Call(writer, typeof(Utf8JsonWriter).GetMethod(nameof(Utf8JsonWriter.WriteNull), [typeof(JsonEncodedText)])!, name);
        if (Nullable.GetUnderlyingType(valueType) is { } underlying)
        {
            var present = Expression.Call(writer, GetPrimitiveWriter(underlying)!, name, Expression.Property(value, "Value"));
            return Expression.IfThenElse(Expression.Property(value, "HasValue"), present, writeNull);
        }

        var write = Expression.Call(writer, GetPrimitiveWriter(valueType)!, name, value);
        return valueType.IsValueType
            ? write
            : Expression.IfThenElse(Expression.ReferenceEqual(value, Expression.Constant(null, valueType)), writeNull, write);
    }

    /// <summary>The name-and-value method for the primitives <see cref="JsonLeafWriter{TValue}"/> writes directly.</summary>
    private static MethodInfo? GetPrimitiveWriter(Type type)
    {
        var method = type == typeof(int) || type == typeof(long) || type == typeof(decimal) || type == typeof(double) ? nameof(Utf8JsonWriter.WriteNumber)
            : type == typeof(bool) ? nameof(Utf8JsonWriter.WriteBoolean)
            : type == typeof(string) || type == typeof(Guid) || type == typeof(DateTime) || type == typeof(DateTimeOffset) ? nameof(Utf8JsonWriter.WriteString)
            : null;
        return method is null ? null : typeof(Utf8JsonWriter).GetMethod(method, [typeof(JsonEncodedText), type]);
    }
}
