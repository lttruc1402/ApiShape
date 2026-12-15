using System.Collections;
using System.Text.Json;
using ApiShape.Internal.Json;

namespace ApiShape;

public sealed partial class FieldSelector
{
    /// <summary>
    /// Writes the fields selected by <paramref name="fieldExpression"/> as the JSON that projecting <paramref name="source"/>
    /// into <typeparamref name="TTarget"/> and serializing it would produce, without creating the target object.
    /// Only selected fields are written. Names, converters and ignore conditions come from <typeparamref name="TTarget"/>'s
    /// contract in <paramref name="options"/>.
    /// </summary>
    /// <typeparam name="TSource">The source type; values are read by their runtime type.</typeparam>
    /// <typeparam name="TTarget">The DTO type whose JSON contract shapes the output.</typeparam>
    /// <param name="writer">The writer the JSON object is written to.</param>
    /// <param name="source">The object whose fields are written.</param>
    /// <param name="fieldExpression">The fields to write, such as <c>id,customer[name]</c>; <c>|i</c> writes every field.</param>
    /// <param name="options">Serializer options; <see cref="JsonSerializerOptions.Default"/> when null. They are made read-only.</param>
    /// <exception cref="FormatException"><paramref name="fieldExpression"/> is malformed. Nothing has been written.</exception>
    public void WriteJson<TSource, TTarget>(Utf8JsonWriter writer, TSource source, string fieldExpression, JsonSerializerOptions? options = null)
        where TSource : notnull
        where TTarget : class, new()
        => WriteJson(writer, source, typeof(TTarget), fieldExpression, options);

    /// <inheritdoc cref="WriteJson{TSource, TTarget}(Utf8JsonWriter, TSource, string, JsonSerializerOptions?)"/>
    /// <param name="writer">The writer the JSON object is written to.</param>
    /// <param name="source">The object whose fields are written.</param>
    /// <param name="targetType">The DTO type whose JSON contract shapes the output: a class with a public parameterless constructor.</param>
    /// <param name="fieldExpression">The fields to write, such as <c>id,customer[name]</c>; <c>|i</c> writes every field.</param>
    /// <param name="options">Serializer options; <see cref="JsonSerializerOptions.Default"/> when null. They are made read-only.</param>
    /// <exception cref="ArgumentException"><paramref name="targetType"/> cannot be created.</exception>
    public void WriteJson(Utf8JsonWriter writer, object source, Type targetType, string fieldExpression, JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(source);
        EnsureTargetType(targetType);
        var scope = GetOrParseFields(fieldExpression).Root;
        options = PrepareJsonOptions(options);

        WriteJsonObject(writer, source, GetJsonPlan(scope, source.GetType(), targetType, options), options);
    }

    /// <summary>Parses <paramref name="fieldExpression"/> (and caches it) without selecting anything.</summary>
    /// <exception cref="FormatException"><paramref name="fieldExpression"/> is malformed.</exception>
    public void ValidateFieldExpression(string fieldExpression) => _ = GetOrParseFields(fieldExpression);

    /// <summary>Whether <paramref name="type"/> can be a selection target: a concrete class with a public parameterless constructor.</summary>
    public static bool IsValidTargetType(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        // Looking up the constructor is reflection; callers check on every write, so the answer is cached per type.
        return ValidTargetTypes.GetOrAdd(type, static type =>
            type is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false } && type.GetConstructor(Type.EmptyTypes) is not null);
    }

    private static readonly ConcurrentDictionary<Type, bool> ValidTargetTypes = new();

    private static void EnsureTargetType(Type targetType)
    {
        ArgumentNullException.ThrowIfNull(targetType);
        if (!IsValidTargetType(targetType))
            throw new ArgumentException($"'{targetType}' must be a concrete class with a public parameterless constructor.", nameof(targetType));
    }

    /// <summary>
    /// Writes a JSON array with one object per source, as <see cref="WriteJson{TSource, TTarget}"/> would write it.
    /// Null sources are written as <c>null</c>.
    /// </summary>
    /// <typeparam name="TSource">The source element type; values are read by their runtime type.</typeparam>
    /// <typeparam name="TTarget">The DTO type whose JSON contract shapes each element.</typeparam>
    /// <param name="writer">The writer the JSON array is written to.</param>
    /// <param name="sources">The objects to write, one array element each.</param>
    /// <param name="fieldExpression">The fields to write for each object, such as <c>id,customer[name]</c>; <c>|i</c> writes every field.</param>
    /// <param name="options">Serializer options; <see cref="JsonSerializerOptions.Default"/> when null. They are made read-only.</param>
    /// <exception cref="FormatException"><paramref name="fieldExpression"/> is malformed. Nothing has been written.</exception>
    public void WriteJsonArray<TSource, TTarget>(Utf8JsonWriter writer, IEnumerable<TSource> sources, string fieldExpression, JsonSerializerOptions? options = null)
        where TTarget : class, new()
        => WriteJsonArray(writer, sources, typeof(TTarget), fieldExpression, options);

    /// <inheritdoc cref="WriteJsonArray{TSource, TTarget}(Utf8JsonWriter, IEnumerable{TSource}, string, JsonSerializerOptions?)"/>
    /// <param name="writer">The writer the JSON array is written to.</param>
    /// <param name="sources">The objects to write, one array element each.</param>
    /// <param name="targetType">The DTO type whose JSON contract shapes each element: a class with a public parameterless constructor.</param>
    /// <param name="fieldExpression">The fields to write for each object, such as <c>id,customer[name]</c>; <c>|i</c> writes every field.</param>
    /// <param name="options">Serializer options; <see cref="JsonSerializerOptions.Default"/> when null. They are made read-only.</param>
    /// <exception cref="ArgumentException"><paramref name="targetType"/> cannot be created.</exception>
    public void WriteJsonArray(Utf8JsonWriter writer, IEnumerable sources, Type targetType, string fieldExpression, JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(sources);
        EnsureTargetType(targetType);
        var scope = GetOrParseFields(fieldExpression).Root;
        options = PrepareJsonOptions(options);

        writer.WriteStartArray();
        Type? planType = null;
        JsonProjectionPlan? plan = null;
        foreach (var source in sources)
        {
            if (source is null)
            {
                writer.WriteNullValue();
                continue;
            }

            var sourceType = source.GetType();
            if (sourceType != planType)
            {
                plan = GetJsonPlan(scope, sourceType, targetType, options);
                planType = sourceType;
            }

            WriteJsonObject(writer, source, plan!, options);
        }
        writer.WriteEndArray();
    }

    private static JsonSerializerOptions PrepareJsonOptions(JsonSerializerOptions? options)
    {
        options ??= JsonSerializerOptions.Default;
        if (!options.IsReadOnly)
            options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    private JsonProjectionPlan GetJsonPlan(SelectionScope scope, Type sourceType, Type targetType, JsonSerializerOptions options)
        => scope.JsonPlans.GetOrAdd((sourceType, targetType, options),
            static (key, state) => JsonProjectionPlan.Build(state.Selector.GetProjectionPlan(state.Scope, key.Source, key.Target),
                key.Source, key.Target, key.Options, orderByContract: state.Scope.Exclude),
            (Selector: this, Scope: scope));

    private void WriteJsonObject(Utf8JsonWriter writer, object source, JsonProjectionPlan plan, JsonSerializerOptions options)
    {
        if (plan.SerializeProjectedTarget)
        {
            SerializeProjected(writer, source, plan);
            return;
        }

        writer.WriteStartObject();
        if (plan.IsFlat)
        {
            WriteLeaves(writer, source, plan);
            writer.WriteEndObject();
            return;
        }

        ExecuteJson(writer, JsonFrame.ForObject(source, plan, depth: 0, trackedForCycles: false), options);
    }

    private void SerializeProjected(Utf8JsonWriter writer, object source, JsonProjectionPlan plan)
    {
        var target = plan.CreateTarget();
        Project(source, target, plan.Projection);
        JsonSerializer.Serialize(writer, target, plan.TargetTypeInfo);
    }

    /// <summary>Writes every field of a flat plan: a single run of plain fields, or nothing.</summary>
    private static void WriteLeaves(Utf8JsonWriter writer, object source, JsonProjectionPlan plan)
    {
        if (plan.Runs.Length > 0)
            plan.Runs[0]!.Write(writer, source);
    }

    /// <summary>
    /// Walks the selection with an explicit stack instead of recursion. The start of the root object has been written;
    /// every frame closes its object or array when it is popped.
    /// </summary>
    private void ExecuteJson(Utf8JsonWriter writer, JsonFrame root, JsonSerializerOptions options)
    {
        PooledStack<JsonFrame> pending = default;
        HashSet<object>? activeElements = null;
        try
        {
            pending.Push(in root);
            while (pending.Count > 0)
            {
                // The reference is only used before anything is pushed: a push may move the stack's items.
                ref var frame = ref pending.PeekRef();
                var pushedChild = frame.IsCollection
                    ? AdvanceJsonCollection(writer, ref frame, ref pending, ref activeElements, options)
                    : AdvanceJsonObject(writer, ref frame, ref pending, ref activeElements, options);
                if (pushedChild)
                    continue;

                var done = pending.Pop();
                if (done.IsCollection)
                {
                    done.Cursor.Dispose();
                    writer.WriteEndArray();
                }
                else
                {
                    if (done.TrackedForCycles)
                        activeElements!.Remove(done.Source);
                    writer.WriteEndObject();
                }
            }
        }
        finally
        {
            while (pending.TryPop(out var frame))
                frame.Cursor.Dispose();
            pending.Dispose();
        }
    }

    private bool AdvanceJsonObject(Utf8JsonWriter writer, ref JsonFrame frame, ref PooledStack<JsonFrame> pending,
        ref HashSet<object>? activeElements, JsonSerializerOptions options)
    {
        var fields = frame.Plan!.Fields;
        for (var index = frame.NextIndex; index < fields.Length; index++)
        {
            ref readonly var field = ref fields[index];
            if (field.Kind == ProjectionKind.Copy)
            {
                // Plain fields come in runs; the run writes them all and the loop continues after it.
                var run = frame.Plan.Runs[index]!;
                run.Write(writer, frame.Source);
                index = run.End - 1;
                continue;
            }

            var mapping = field.Mapping;
            var value = mapping.SourceGetter.Get(frame.Source);
            if (!field.ShouldWrite(value))
                continue;

            writer.WritePropertyName(field.Name);
            if (value is null)
            {
                writer.WriteNullValue();
                continue;
            }

            var depth = CheckDepth(frame.Depth + 1);
            if (field.Kind is ProjectionKind.NestedObject or ProjectionKind.WholeObject)
            {
                var plan = GetJsonPlan(field.Children!, value.GetType(), mapping.TargetSetter.Property.PropertyType, options);
                if (plan.SerializeProjectedTarget)
                {
                    SerializeProjected(writer, value, plan);
                    continue;
                }

                writer.WriteStartObject();
                if (plan.IsFlat)
                {
                    WriteLeaves(writer, value, plan);
                    writer.WriteEndObject();
                    continue;
                }

                var tracked = field.Kind == ProjectionKind.WholeObject;
                if (tracked)
                    TrackForCycles(ref activeElements, value);
                frame.NextIndex = index + 1;
                pending.Push(JsonFrame.ForObject(value, plan, depth, tracked));
                return true;
            }

            var wholeGraph = field.Kind == ProjectionKind.WholeCollection;
            writer.WriteStartArray();
            frame.NextIndex = index + 1;
            pending.Push(JsonFrame.ForCollection(value, mapping.CollectionProjection!, field.Children!, depth, wholeGraph));
            return true;
        }

        return false;
    }

    private bool AdvanceJsonCollection(Utf8JsonWriter writer, ref JsonFrame frame, ref PooledStack<JsonFrame> pending,
        ref HashSet<object>? activeElements, JsonSerializerOptions options)
    {
        var projection = frame.Projection!;
        while (frame.Cursor.MoveNext(frame.Source, out var element))
        {
            if (element is null)
            {
                writer.WriteNullValue();
                continue;
            }

            var elementType = element.GetType();
            if (elementType != frame.ElementSourceType)
            {
                frame.ElementPlan = GetJsonPlan(frame.Scope!, elementType, projection.TargetElementType, options);
                frame.ElementSourceType = elementType;
            }

            var plan = frame.ElementPlan!;
            if (plan.SerializeProjectedTarget)
            {
                SerializeProjected(writer, element, plan);
                continue;
            }

            writer.WriteStartObject();
            if (plan.IsFlat)
            {
                WriteLeaves(writer, element, plan);
                writer.WriteEndObject();
                continue;
            }

            if (frame.WholeGraph)
                TrackForCycles(ref activeElements, element);

            var depth = CheckDepth(frame.Depth + 1);
            var tracked = frame.WholeGraph;
            pending.Push(JsonFrame.ForObject(element, plan, depth, tracked));
            return true;
        }

        return false;
    }

    /// <summary>One unit of pending work: an open JSON object being filled, or an open JSON array of projected elements.</summary>
    private struct JsonFrame
    {
        public object Source;
        public int Depth;

        // Object frames
        public JsonProjectionPlan? Plan;
        public int NextIndex;
        public bool TrackedForCycles;

        // Collection frames
        public CollectionProjection? Projection;
        public SelectionScope? Scope;
        public SequenceCursor Cursor;
        public Type? ElementSourceType;
        public JsonProjectionPlan? ElementPlan;
        public bool WholeGraph;

        public readonly bool IsCollection => Projection is not null;

        public static JsonFrame ForObject(object source, JsonProjectionPlan plan, int depth, bool trackedForCycles)
            => new() { Source = source, Plan = plan, Depth = depth, TrackedForCycles = trackedForCycles };

        public static JsonFrame ForCollection(object source, CollectionProjection projection, SelectionScope scope, int depth, bool wholeGraph)
            => new() { Source = SequenceCursor.Normalize(source), Projection = projection, Scope = scope, Depth = depth, WholeGraph = wholeGraph };
    }
}
