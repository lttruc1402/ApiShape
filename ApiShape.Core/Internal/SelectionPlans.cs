namespace ApiShape.Internal;

internal enum ProjectionKind : byte
{
    /// <summary>Copy (or convert) the value as is.</summary>
    Copy,
    /// <summary>Create the target object and continue into the nested fields.</summary>
    NestedObject,
    /// <summary>Project each element with the nested fields.</summary>
    NestedCollection,
    /// <summary>Project each element with all of its fields, following collections all the way down.</summary>
    WholeCollection,
    /// <summary>Create the target object and project it with all of its fields, following nested objects all the way down.</summary>
    WholeObject,
}

internal readonly struct PlannedProjection(PropertyMapping mapping, ProjectionKind kind, SelectionScope? children)
{
    public readonly PropertyMapping Mapping = mapping;
    public readonly ProjectionKind Kind = kind;
    public readonly SelectionScope? Children = children;
}

/// <summary>What to copy from one source type to one target type for one selection scope.</summary>
internal sealed class ProjectionPlan
{
    /// <summary>Every field in output order.</summary>
    public readonly PlannedProjection[] Fields;

    /// <summary>Copies the plain fields, all at once, before the nested ones are walked.</summary>
    public readonly FlatCopier Copier;

    /// <summary>The fields that continue into a nested object or collection.</summary>
    public readonly PlannedProjection[] Nested;

    public ProjectionPlan(PlannedProjection[] fields, Type sourceType, Type targetType)
    {
        Fields = fields;
        var copies = Array.FindAll(fields, static field => field.Kind == ProjectionKind.Copy);
        Copier = new FlatCopier(Array.ConvertAll(copies, static field => field.Mapping), sourceType, targetType);
        Nested = Array.FindAll(fields, static field => field.Kind != ProjectionKind.Copy);
    }

    /// <summary>Set when every field is a plain copy, so no traversal is needed.</summary>
    public bool IsFlat => Nested.Length == 0;
}

internal readonly struct PlannedSourceField(string name, IPropertyGetter getter, SelectionScope? children)
{
    public readonly string Name = name;
    public readonly IPropertyGetter Getter = getter;
    public readonly SelectionScope? Children = children;
}

/// <summary>
/// What to read from one source type for one selection scope, independent of any target type.
/// Output formats that do not build a target object (dictionaries, writers) consume this plan.
/// </summary>
internal sealed class SourcePlan
{
    public readonly PlannedSourceField[] Fields;
    public readonly bool IsFlat;

    /// <summary>At the index of each run of consecutive plain fields, the run that reads them; null elsewhere.</summary>
    public readonly DictionaryLeafRun?[] Runs;

    public SourcePlan(PlannedSourceField[] fields, Type sourceType)
    {
        Fields = fields;
        IsFlat = Array.TrueForAll(fields, static field => field.Children is null);
        Runs = new DictionaryLeafRun?[fields.Length];
        for (var start = 0; start < fields.Length;)
        {
            var end = start;
            while (end < fields.Length && fields[end].Children is null)
                end++;
            if (end > start)
                Runs[start] = new DictionaryLeafRun(fields, start, end, sourceType);
            start = Math.Max(end, start + 1);
        }
    }
}
