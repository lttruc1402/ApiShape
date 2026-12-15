using System.Collections;

namespace ApiShape;

public sealed partial class FieldSelector
{
    private readonly ConcurrentDictionary<Type, NamedTable<NamedPropertyGetter>> _dictionaryGettersByType = new();

    /// <summary>Projects the selected properties into a dictionary. Nested collections contain one dictionary per item.</summary>
    /// <exception cref="FormatException"><paramref name="fieldExpression"/> is malformed.</exception>
    public Dictionary<string, object?> Select<TSource>(TSource source, string fieldExpression)
        where TSource : notnull
    {
        ArgumentNullException.ThrowIfNull(source);
        var scope = GetOrParseFields(fieldExpression).Root;

        var plan = GetSourcePlan(scope, source.GetType());
        var output = new Dictionary<string, object?>(plan.Fields.Length, StringComparer.Ordinal);
        if (plan.IsFlat)
            FillFlat(source, output, plan);
        else
            ExecuteDictionaryProjection(DictionaryFrame.ForObject(source, output, plan, depth: 0));
        return output;
    }

    /// <summary>The readable properties of <paramref name="type"/>, keyed by output name, in declaration order.</summary>
    private NamedTable<NamedPropertyGetter> GetDictionaryGetters(Type type)
        => _dictionaryGettersByType.GetOrAdd(type, static (inputType, selector) =>
        {
            Dictionary<string, NamedPropertyGetter> getters = new(StringComparer.Ordinal);
            foreach (var property in inputType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.IsReadableProperty())
                {
                    var name = GetJsonPropertyName(property) ?? selector._convertPropertyName(property.Name);
                    getters.TryAdd(name, new NamedPropertyGetter(name, property.CreatePropertyGetter(inputType)));
                }
            }

            return new NamedTable<NamedPropertyGetter>(getters);
        }, this);

    private SourcePlan GetSourcePlan(SelectionScope scope, Type sourceType)
        => scope.SourcePlans.GetOrAdd(sourceType,
            static (type, state) => state.Selector.BuildSourcePlan(type, state.Scope), (Selector: this, Scope: scope));

    private SourcePlan BuildSourcePlan(Type sourceType, SelectionScope scope)
    {
        var resolved = scope.Resolve(GetDictionaryGetters(sourceType));
        var fields = new PlannedSourceField[resolved.Count];
        for (var index = 0; index < fields.Length; index++)
        {
            var (property, children) = resolved[index];
            fields[index] = new PlannedSourceField(property.Name, property.Getter, children);
        }

        return new SourcePlan(fields, sourceType);
    }

    /// <summary>Reads every field of a flat plan: a single run of plain fields, or nothing.</summary>
    private static void FillFlat(object input, Dictionary<string, object?> output, SourcePlan plan)
    {
        if (plan.Runs.Length > 0)
            plan.Runs[0]!.Fill(output, input);
    }

    /// <summary>Walks the selection with an explicit stack instead of recursion.</summary>
    private void ExecuteDictionaryProjection(DictionaryFrame root)
    {
        PooledStack<DictionaryFrame> pending = default;
        try
        {
            pending.Push(in root);
            while (pending.Count > 0)
            {
                // The reference is only used before anything is pushed: a push may move the stack's items.
                ref var frame = ref pending.PeekRef();
                var pushedChild = frame.Items is null
                    ? AdvanceDictionaryObject(ref frame, ref pending)
                    : AdvanceDictionaryCollection(ref frame, ref pending);
                if (!pushedChild)
                    pending.Pop().Cursor.Dispose();
            }
        }
        finally
        {
            while (pending.TryPop(out var frame))
                frame.Cursor.Dispose();
            pending.Dispose();
        }
    }

    private bool AdvanceDictionaryObject(ref DictionaryFrame frame, ref PooledStack<DictionaryFrame> pending)
    {
        var fields = frame.Plan!.Fields;
        for (var index = frame.NextIndex; index < fields.Length; index++)
        {
            ref readonly var field = ref fields[index];
            if (field.Children is null)
            {
                // Plain fields come in runs; the run reads them all and the loop continues after it.
                var run = frame.Plan.Runs[index]!;
                run.Fill(frame.Output!, frame.Source);
                index = run.End - 1;
                continue;
            }

            var value = field.Getter.Get(frame.Source);
            if (value is null || field.Children is not { } children)
            {
                frame.Output![field.Name] = value;
                continue;
            }

            var depth = CheckDepth(frame.Depth + 1);
            if (value is IEnumerable items and not string)
            {
                var list = new List<Dictionary<string, object?>?>(items is ICollection collection ? collection.Count : 0);
                frame.Output![field.Name] = list;
                frame.NextIndex = index + 1;
                pending.Push(DictionaryFrame.ForCollection(items, list, children, depth));
                return true;
            }

            var plan = GetSourcePlan(children, value.GetType());
            var nested = new Dictionary<string, object?>(plan.Fields.Length, StringComparer.Ordinal);
            frame.Output![field.Name] = nested;
            if (plan.IsFlat)
            {
                FillFlat(value, nested, plan);
                continue;
            }

            frame.NextIndex = index + 1;
            pending.Push(DictionaryFrame.ForObject(value, nested, plan, depth));
            return true;
        }

        return false;
    }

    private bool AdvanceDictionaryCollection(ref DictionaryFrame frame, ref PooledStack<DictionaryFrame> pending)
    {
        while (frame.Cursor.MoveNext(frame.Source, out var current))
        {
            if (current is not { } item)
            {
                frame.Items!.Add(null);
                continue;
            }

            var itemType = item.GetType();
            if (itemType != frame.ItemSourceType)
            {
                frame.ItemPlan = GetSourcePlan(frame.Scope!, itemType);
                frame.ItemSourceType = itemType;
            }

            var plan = frame.ItemPlan!;
            var output = new Dictionary<string, object?>(plan.Fields.Length, StringComparer.Ordinal);
            frame.Items!.Add(output);
            if (plan.IsFlat)
            {
                FillFlat(item, output, plan);
                continue;
            }

            var depth = CheckDepth(frame.Depth + 1);
            pending.Push(DictionaryFrame.ForObject(item, output, plan, depth));
            return true;
        }

        return false;
    }

    /// <summary>One unit of pending work: either an object being read into a dictionary or a collection of them.</summary>
    private struct DictionaryFrame
    {
        public object Source;
        public int Depth;

        // Object frames
        public Dictionary<string, object?>? Output;
        public SourcePlan? Plan;
        public int NextIndex;

        // Collection frames
        public List<Dictionary<string, object?>?>? Items;
        public SelectionScope? Scope;
        public SequenceCursor Cursor;
        public Type? ItemSourceType;
        public SourcePlan? ItemPlan;

        public static DictionaryFrame ForObject(object source, Dictionary<string, object?> output, SourcePlan plan, int depth)
            => new() { Source = source, Output = output, Plan = plan, Depth = depth };

        public static DictionaryFrame ForCollection(IEnumerable source, List<Dictionary<string, object?>?> items, SelectionScope scope, int depth)
            => new() { Source = SequenceCursor.Normalize(source), Items = items, Scope = scope, Depth = depth };
    }

    private readonly record struct NamedPropertyGetter(string Name, IPropertyGetter Getter);
}
