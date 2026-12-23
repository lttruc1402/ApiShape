namespace ApiShape.Internal;

/// <summary>One field in a selection; <see cref="Children"/> is set when the field has a nested list, as in <c>Address[City]</c>.</summary>
internal sealed class FieldSelectionNode(string name)
{
    public string Name { get; } = name;
    public SelectionScope? Children { get; internal set; }
}

/// <summary>
/// The fields selected at one level of an expression. Plans resolved against concrete types are cached here,
/// so they live exactly as long as the parsed expression that owns the scope.
/// </summary>
internal sealed class SelectionScope(bool exclude)
{
    private readonly List<FieldSelectionNode> _fields = [];
    private FrozenDictionary<string, FieldSelectionNode>? _fieldsByName;

    /// <summary>True when the listed fields are left out rather than picked. Applies to every level of an expression.</summary>
    public bool Exclude { get; } = exclude;

    public IReadOnlyList<FieldSelectionNode> Fields => _fields;

    public PlanCache<(Type Source, Type Target), ProjectionPlan> ProjectionPlans { get; } = new();
    public PlanCache<Type, SourcePlan> SourcePlans { get; } = new();
    public PlanCache<(Type Source, Type Target, System.Text.Json.JsonSerializerOptions Options), Json.JsonProjectionPlan> JsonPlans { get; } = new();

    /// <summary>A scope that selects every field with no nested lists: an exclusion of nothing.</summary>
    public static SelectionScope CreateAllFields() => new(exclude: true);

    internal void Add(FieldSelectionNode field) => _fields.Add(field);

    /// <summary>
    /// Merges fields of this level that have the same name into the first of them. Nested lists are joined, still
    /// unmerged themselves; a field named without a nested list is selected (or excluded) whole.
    /// </summary>
    internal void MergeRepeatedFields()
    {
        if (_fields.Count < 2)
            return;

        Dictionary<string, FieldSelectionNode> firstByName = new(_fields.Count, StringComparer.Ordinal);
        _fields.RemoveAll(field =>
        {
            if (firstByName.TryAdd(field.Name, field))
                return false;

            var first = firstByName[field.Name];
            if (first.Children is not null && field.Children is not null)
                first.Children._fields.AddRange(field.Children._fields);
            else
                first.Children = null;
            return true;
        });
    }

    /// <summary>
    /// Matches this scope against the members a type offers, in output order: the listed order when picking,
    /// the type's order when excluding. Each match carries the nested scope it continues into, if any.
    /// </summary>
    public List<(T Item, SelectionScope? Children)> Resolve<T>(NamedTable<T> available)
    {
        List<(T Item, SelectionScope? Children)> resolved = new(Exclude ? available.InOrder.Length : _fields.Count);
        if (!Exclude)
        {
            foreach (var field in _fields)
            {
                if (available.ByName.TryGetValue(field.Name, out var item))
                    resolved.Add((item, field.Children));
            }

            return resolved;
        }

        // Declaration order, not the lookup's: a frozen dictionary's order follows string hashes, which differ between
        // processes, so the same selection would come out in a different order on every instance.
        var fieldsByName = _fieldsByName ??= BuildLookup(_fields);
        foreach (var (name, item) in available.InOrder)
        {
            fieldsByName.TryGetValue(name, out var field);
            if (field is { Children: null })
                continue;
            resolved.Add((item, field?.Children));
        }

        return resolved;
    }

    private static FrozenDictionary<string, FieldSelectionNode> BuildLookup(List<FieldSelectionNode> fields)
    {
        Dictionary<string, FieldSelectionNode> lookup = new(fields.Count, StringComparer.Ordinal);
        foreach (var field in fields)
            lookup.TryAdd(field.Name, field);
        return lookup.ToFrozenDictionary(StringComparer.Ordinal);
    }
}

/// <summary>Members by name, and the same members in the type's declaration order.</summary>
internal sealed class NamedTable<T>
{
    public NamedTable(Dictionary<string, T> inInsertionOrder)
    {
        // A dictionary that has only been added to enumerates in insertion order.
        InOrder = [.. inInsertionOrder];
        ByName = inInsertionOrder.ToFrozenDictionary(StringComparer.Ordinal);
    }

    public FrozenDictionary<string, T> ByName { get; }
    public KeyValuePair<string, T>[] InOrder { get; }
}

/// <summary>A thread-safe cache tuned for keys that repeat: the last hit is checked before the dictionary.</summary>
internal sealed class PlanCache<TKey, TValue>
    where TKey : notnull
    where TValue : class
{
    private Entry? _last;
    private ConcurrentDictionary<TKey, TValue>? _entries;

    public TValue GetOrAdd<TState>(TKey key, Func<TKey, TState, TValue> factory, TState state)
    {
        if (_last is { } last && EqualityComparer<TKey>.Default.Equals(last.Key, key))
            return last.Value;

        var entries = _entries ?? Interlocked.CompareExchange(ref _entries, new ConcurrentDictionary<TKey, TValue>(), null) ?? _entries;
        var value = entries.GetOrAdd(key, factory, state);
        _last = new Entry(key, value);
        return value;
    }

    private sealed record Entry(TKey Key, TValue Value);
}
