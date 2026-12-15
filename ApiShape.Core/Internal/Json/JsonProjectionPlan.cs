using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace ApiShape.Internal.Json;

/// <summary>When a property is left out of the output, as the contract's ignore condition decides.</summary>
internal enum JsonIgnoreMode : byte
{
    Never,
    WhenNull,
    WhenDefault,
    /// <summary>A predicate set through contract customization; it needs the value boxed.</summary>
    Custom,
}

internal readonly struct JsonPlannedField(JsonEncodedText name, ProjectionKind kind, PropertyMapping mapping,
    JsonLeafWriter? leaf, SelectionScope? children, JsonIgnoreMode ignoreMode, Func<object, object?, bool>? customShouldSerialize)
{
    /// <summary>The name from the target DTO's contract, pre-encoded.</summary>
    public readonly JsonEncodedText Name = name;
    public readonly ProjectionKind Kind = kind;
    public readonly PropertyMapping Mapping = mapping;

    /// <summary>Set for <see cref="ProjectionKind.Copy"/> fields.</summary>
    public readonly JsonLeafWriter? Leaf = leaf;

    /// <summary>The scope nested values and collection elements continue into.</summary>
    public readonly SelectionScope? Children = children;

    public readonly JsonIgnoreMode IgnoreMode = ignoreMode;
    public readonly Func<object, object?, bool>? CustomShouldSerialize = customShouldSerialize;

    /// <summary>Whether a nested (reference-typed) value is written.</summary>
    public bool ShouldWrite(object? value) => IgnoreMode switch
    {
        JsonIgnoreMode.WhenNull or JsonIgnoreMode.WhenDefault => value is not null,
        JsonIgnoreMode.Custom => CustomShouldSerialize!(null!, value),
        _ => true,
    };
}

/// <summary>
/// How to write one source type as JSON shaped like one target DTO, for one selection scope.
/// When the DTO's contract cannot be reproduced field by field, the plan projects into the DTO and lets the serializer write it.
/// </summary>
internal sealed class JsonProjectionPlan
{
    public readonly JsonPlannedField[] Fields;
    public readonly bool IsFlat;

    /// <summary>At the index of each run of consecutive plain fields, the run that writes them; null elsewhere.</summary>
    public readonly JsonLeafRun?[] Runs;

    /// <summary>The projection to run when <see cref="SerializeProjectedTarget"/> is set.</summary>
    public readonly ProjectionPlan Projection;
    public readonly JsonTypeInfo TargetTypeInfo;
    public readonly Func<object> CreateTarget;
    public readonly bool SerializeProjectedTarget;

    private JsonProjectionPlan(JsonPlannedField[] fields, ProjectionPlan projection, JsonTypeInfo targetTypeInfo,
        Func<object> createTarget, bool serializeProjectedTarget, Type sourceType)
    {
        Fields = fields;
        IsFlat = Array.TrueForAll(fields, static field => field.Kind == ProjectionKind.Copy);
        Runs = new JsonLeafRun?[fields.Length];
        for (var start = 0; start < fields.Length;)
        {
            var end = start;
            while (end < fields.Length && fields[end].Kind == ProjectionKind.Copy)
                end++;
            if (end > start)
                Runs[start] = new JsonLeafRun(fields, start, end, sourceType);
            start = Math.Max(end, start + 1);
        }

        Projection = projection;
        TargetTypeInfo = targetTypeInfo;
        CreateTarget = createTarget;
        SerializeProjectedTarget = serializeProjectedTarget;
    }

    /// <param name="projection">The mapping plan the JSON plan writes.</param>
    /// <param name="sourceType">The runtime type of the source objects.</param>
    /// <param name="targetType">The DTO type whose contract shapes the output.</param>
    /// <param name="options">The serializer options the contract is resolved with.</param>
    /// <param name="orderByContract">
    /// Whether fields follow the contract's order, as the serializer writes them (<see cref="JsonPropertyOrderAttribute"/>
    /// included), rather than the order they were listed in: set for whole-type selections.
    /// </param>
    public static JsonProjectionPlan Build(ProjectionPlan projection, Type sourceType, Type targetType, JsonSerializerOptions options,
        bool orderByContract)
    {
        var typeInfo = options.GetTypeInfo(targetType);
        var createTarget = ObjectFactory.For(targetType);
        var properties = GetPropertiesByClrName(typeInfo);
        if (properties is null)
            return new JsonProjectionPlan([], projection, typeInfo, createTarget, serializeProjectedTarget: true, sourceType);

        List<JsonPlannedField> fields = new(projection.Fields.Length);
        List<int> contractPositions = new(projection.Fields.Length);
        foreach (var field in projection.Fields)
        {
            // Not in the contract: [JsonIgnore], or not serialized at all.
            if (!properties.TryGetValue(field.Mapping.TargetSetter.Property.Name, out var property))
                continue;

            JsonLeafWriter? leaf = null;
            if (field.Kind == ProjectionKind.Copy)
            {
                if (!field.Mapping.CanCopyValue)
                    continue;

                leaf = JsonLeafWriter.TryCreate(field.Mapping, property, options);
                if (leaf is null)
                    return new JsonProjectionPlan([], projection, typeInfo, createTarget, serializeProjectedTarget: true, sourceType);
            }

            var children = field.Children;
            var (ignoreMode, customShouldSerialize) = GetIgnoreRule(property, options);
            fields.Add(new JsonPlannedField(JsonEncodedText.Encode(property.Name, options.Encoder), field.Kind, field.Mapping,
                leaf, children, ignoreMode, customShouldSerialize));
            contractPositions.Add(typeInfo.Properties.IndexOf(property));
        }

        if (orderByContract)
            fields = [.. fields.Select((field, index) => (field, position: contractPositions[index])).OrderBy(pair => pair.position).Select(pair => pair.field)];

        return new JsonProjectionPlan([.. fields], projection, typeInfo, createTarget, serializeProjectedTarget: false, sourceType);
    }

    /// <summary>
    /// The property's ignore rule: its own [JsonIgnore] condition first, then a predicate set by contract customization,
    /// then the options-wide <see cref="JsonSerializerOptions.DefaultIgnoreCondition"/>. Built-in conditions are applied
    /// by the typed writers so values are never boxed just to be tested.
    /// </summary>
    private static (JsonIgnoreMode Mode, Func<object, object?, bool>? Custom) GetIgnoreRule(JsonPropertyInfo property, JsonSerializerOptions options)
    {
        var attribute = (property.AttributeProvider as PropertyInfo)?.GetCustomAttribute<JsonIgnoreAttribute>();
        switch (attribute?.Condition)
        {
            case JsonIgnoreCondition.Never: return (JsonIgnoreMode.Never, null);
            case JsonIgnoreCondition.WhenWritingNull: return (JsonIgnoreMode.WhenNull, null);
            case JsonIgnoreCondition.WhenWritingDefault: return (JsonIgnoreMode.WhenDefault, null);
        }

        if (property.ShouldSerialize is { } custom)
            return (JsonIgnoreMode.Custom, custom);

        return options.DefaultIgnoreCondition switch
        {
            JsonIgnoreCondition.WhenWritingNull => (JsonIgnoreMode.WhenNull, null),
            JsonIgnoreCondition.WhenWritingDefault => (JsonIgnoreMode.WhenDefault, null),
            _ => (JsonIgnoreMode.Never, null),
        };
    }

    /// <summary>The contract's properties by CLR property name, or null when they cannot be matched to CLR properties.</summary>
    private static Dictionary<string, JsonPropertyInfo>? GetPropertiesByClrName(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object || typeInfo.PolymorphismOptions is not null)
            return null;

        Dictionary<string, JsonPropertyInfo> properties = new(typeInfo.Properties.Count, StringComparer.Ordinal);
        foreach (var property in typeInfo.Properties)
        {
            if (property.AttributeProvider is not PropertyInfo clrProperty)
                return null;
            if (property.Get is null)
                continue;
            properties.TryAdd(clrProperty.Name, property);
        }

        return properties;
    }
}
