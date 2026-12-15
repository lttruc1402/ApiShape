using System.Collections;

namespace ApiShape;

public sealed partial class FieldSelector
{
    private readonly ConcurrentDictionary<(Type Input, Type Output), NamedTable<PropertyMapping>> _propertyMappingsByType = new();
    private readonly Lock _propertyMappingsLock = new();
    private readonly SelectionScope _allFields = SelectionScope.CreateAllFields();

    private NamedTable<PropertyMapping> GetOrCreatePropertyMappings(Type inputType, Type outputType)
    {
        var typePair = (inputType, outputType);
        if (_propertyMappingsByType.TryGetValue(typePair, out var cachedMappings))
            return cachedMappings;

        lock (_propertyMappingsLock)
        {
            if (_propertyMappingsByType.TryGetValue(typePair, out cachedMappings))
                return cachedMappings;

            var inputGetters = inputType.GetPropertyGetters(property => _convertPropertyName(property.Name), StringComparer.Ordinal);
            var outputSetters = outputType.GetPropertySetters(property => _convertPropertyName(property.Name), StringComparer.Ordinal);
            Dictionary<string, PropertyMapping> mappings = new(outputSetters.Count, StringComparer.Ordinal);

            // Mappings are added in the target's declaration order, which whole-type selections (|i) follow.
            var declared = outputType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
            foreach (var (name, setter) in outputSetters.OrderBy(pair => IndexOfProperty(declared, pair.Value.Property)))
            {
                if (!inputGetters.TryGetValue(name, out var getter))
                    continue;

                var sourceType = getter.Property.PropertyType;
                var targetType = setter.Property.PropertyType;
                var converterKey = new TypeConversionKey(sourceType, targetType);

                _options.TypeConverters.TryGetValue(converterKey, out var converter);

                // Values the target type already accepts are assigned as is unless collections must be copied.
                var assignable = targetType.IsAssignableFrom(sourceType);
                if (converter is null && (!assignable || (_options.CopyCollections && Nullable.GetUnderlyingType(targetType) is null)))
                    CollectionConverterFactory.TryCreate(sourceType, targetType, out converter);

                var projection = CollectionConverterFactory.TryCreateProjection(sourceType, targetType);
                var projectByDefault = converter is null && projection is not null && !assignable;
                if (projectByDefault)
                    converter = source => ProjectCollection(source, projection!);

                var createNestedTarget = CanCreateNestedTarget(targetType) ? ObjectFactory.For(targetType) : null;

                // An object of another type selected as a whole is projected with all of its fields. Structs (and their
                // nullable forms) are read boxed, once per value.
                var projectsWholeObject = converter is null && projection is null && !assignable && createNestedTarget is not null
                    && IsCompositeSource(sourceType);
                if (projectsWholeObject)
                {
                    var create = createNestedTarget!;
                    converter = source => ProjectWholeObject(source, create(), targetType);
                }

                // Without a converter only assignable values are copied; anything else would fail on every row.
                var canCopyValue = converter is not null || assignable || Nullable.GetUnderlyingType(sourceType) == targetType;
                if (!canCopyValue && projection is null && createNestedTarget is null)
                {
                    // A struct target would have to be built in a box and copied back; rather than leaving it at its
                    // default on every row, refuse the pair.
                    if (IsCompositeStruct(targetType) && IsCompositeSource(sourceType))
                    {
                        throw new NotSupportedException(
                            $"'{outputType}.{setter.Property.Name}' is the struct '{targetType}', which cannot be projected from '{sourceType}'. " +
                            $"Use a class for the target property, the same struct type, or register a converter with AddConverter<{sourceType.Name}, {targetType.Name}>().");
                    }

                    continue;
                }

                var fieldName = GetJsonPropertyName(setter.Property) ?? name;
                mappings.TryAdd(fieldName, PropertyMapping.Create(getter, setter, converter, projection, projectByDefault,
                    canCopyValue, createNestedTarget, projectsWholeObject));
            }

            var propertyMappings = new NamedTable<PropertyMapping>(mappings);
            _propertyMappingsByType[typePair] = propertyMappings;
            return propertyMappings;
        }
    }

    /// <summary>A value with fields of its own: a class or struct that is neither a scalar nor a collection.</summary>
    private static bool IsCompositeSource(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string) || typeof(IEnumerable).IsAssignableFrom(type) || typeof(Delegate).IsAssignableFrom(type))
            return false;
        if (type.IsClass)
            return true;
        return type.IsValueType && !type.IsPrimitive && !type.IsEnum && !IsFrameworkType(type)
            && type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Any(PropertyReflectionExtensions.IsReadableProperty);
    }

    /// <summary>.NET's own structs (DateTime, Guid, KeyValuePair...) are values to the caller, never objects to project.</summary>
    private static bool IsFrameworkType(Type type)
        => type.Namespace is { } ns && (ns == "System" || ns.StartsWith("System.", StringComparison.Ordinal));

    /// <summary>A struct the caller fills field by field: it has public writable properties (unlike DateTime or Guid).</summary>
    private static bool IsCompositeStruct(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsValueType && !type.IsPrimitive && !type.IsEnum && !typeof(IEnumerable).IsAssignableFrom(type)
            && type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Any(property => property.IsWritableProperty());
    }

    /// <summary>The position of <paramref name="property"/> among <paramref name="properties"/>, matched by metadata identity.</summary>
    private static int IndexOfProperty(PropertyInfo[] properties, PropertyInfo property)
        => Array.FindIndex(properties, candidate => candidate.MetadataToken == property.MetadataToken && candidate.Module == property.Module);

    private static bool CanCreateNestedTarget(Type type)
        => type.IsClass && !type.IsAbstract && type != typeof(string) && !typeof(Delegate).IsAssignableFrom(type)
            && type.GetConstructor(Type.EmptyTypes) is not null;

    /// <summary>For tests: whether the plain fields of a plan have been compiled yet.</summary>
    internal bool IsFlatCopyCompiled(string fieldExpression, Type sourceType, Type targetType)
        => GetProjectionPlan(GetOrParseFields(fieldExpression).Root, sourceType, targetType).Copier.IsCompiled;

    /// <summary>For tests: whether every run of plain fields in a root JSON plan has been compiled.</summary>
    internal bool AreJsonRunsCompiled(string fieldExpression, Type sourceType, Type targetType, System.Text.Json.JsonSerializerOptions options)
        => GetJsonPlan(GetOrParseFields(fieldExpression).Root, sourceType, targetType, PrepareJsonOptions(options))
            .Runs.All(run => run is null || run.IsCompiled);

    /// <summary>For tests: whether every run of plain fields in a root dictionary plan has been compiled.</summary>
    internal bool AreDictionaryRunsCompiled(string fieldExpression, Type sourceType)
        => GetSourcePlan(GetOrParseFields(fieldExpression).Root, sourceType).Runs.All(run => run is null || run.IsCompiled);

    private ProjectionPlan GetProjectionPlan(SelectionScope scope, Type sourceType, Type targetType)
        => scope.ProjectionPlans.GetOrAdd((sourceType, targetType),
            static (types, state) => state.Selector.BuildProjectionPlan(types.Source, types.Target, state.Scope), (Selector: this, Scope: scope));

    private ProjectionPlan BuildProjectionPlan(Type sourceType, Type targetType, SelectionScope scope)
    {
        var resolved = scope.Resolve(GetOrCreatePropertyMappings(sourceType, targetType));
        var fields = new PlannedProjection[resolved.Count];
        for (var index = 0; index < fields.Length; index++)
        {
            var (mapping, children) = resolved[index];
            var kind = children is not null && mapping.SupportsNestedSelection
                ? mapping.CollectionProjection is not null ? ProjectionKind.NestedCollection : ProjectionKind.NestedObject
                : mapping.ImplicitCollectionProjection is not null ? ProjectionKind.WholeCollection
                : mapping.ProjectsWholeObject ? ProjectionKind.WholeObject
                : ProjectionKind.Copy;
            // Whole projections continue into the all-fields scope.
            fields[index] = new PlannedProjection(mapping, kind, kind switch
            {
                ProjectionKind.NestedObject or ProjectionKind.NestedCollection => children,
                ProjectionKind.WholeObject or ProjectionKind.WholeCollection => _allFields,
                _ => null,
            });
        }

        return new ProjectionPlan(fields, sourceType, targetType);
    }

    /// <summary>Copies the planned fields from <paramref name="source"/> into <paramref name="target"/>.</summary>
    private void Project(object source, object target, ProjectionPlan plan)
    {
        plan.Copier.Copy(source, target);
        if (plan.IsFlat)
            return;

        ExecuteProjection(ProjectionFrame.ForObject(source, target, plan, depth: 0, trackedForCycles: false));
    }

    /// <summary>Converter behind whole-object projections reached through <see cref="PropertyMapping.MapValue"/>.</summary>
    private object ProjectWholeObject(object source, object target, Type targetType)
    {
        var plan = GetProjectionPlan(_allFields, source.GetType(), targetType);
        plan.Copier.Copy(source, target);
        if (!plan.IsFlat)
        {
            ExecuteProjection(ProjectionFrame.ForObject(source, target, plan, depth: 0, trackedForCycles: true));
        }

        return target;
    }

    /// <summary>Converter behind whole-collection projections reached through <see cref="PropertyMapping.MapValue"/>.</summary>
    private object? ProjectCollection(object source, CollectionProjection projection)
        => ExecuteProjection(ProjectionFrame.ForCollection(source, projection, _allFields, owner: null, setter: null, depth: 0, wholeGraph: true));

    /// <summary>
    /// Walks the selection with an explicit stack instead of recursion, so deep object graphs cannot overflow the call stack.
    /// Returns the materialized collection when <paramref name="root"/> is a collection frame without a setter.
    /// </summary>
    private object? ExecuteProjection(ProjectionFrame root)
    {
        PooledStack<ProjectionFrame> pending = default;
        HashSet<object>? activeElements = null;
        object? rootResult = null;

        try
        {
            pending.Push(in root);
            if (root.TrackedForCycles)
                TrackForCycles(ref activeElements, root.Source);

            while (pending.Count > 0)
            {
                // The reference is only used before anything is pushed: a push may move the stack's items.
                ref var frame = ref pending.PeekRef();
                var pushedChild = frame.IsCollection
                    ? AdvanceCollection(ref frame, ref pending, ref activeElements)
                    : AdvanceObject(ref frame, ref pending, ref activeElements);
                if (pushedChild)
                    continue;

                var done = pending.Pop();
                if (!done.IsCollection)
                {
                    if (done.TrackedForCycles)
                        activeElements!.Remove(done.Source);
                    continue;
                }

                done.Cursor.Dispose();
                var result = done.Projection!.Materialize(done.Buffer!);
                if (done.Setter is null)
                    rootResult = result;
                else
                    done.Setter.Set(done.Target!, result);
            }

            return rootResult;
        }
        finally
        {
            while (pending.TryPop(out var frame))
                frame.Cursor.Dispose();
            pending.Dispose();
        }
    }

    /// <summary>
    /// Maps the remaining nested fields of an object frame; returns true after pushing a frame for a nested value.
    /// The plain fields were copied when the frame was created.
    /// </summary>
    private bool AdvanceObject(ref ProjectionFrame frame, ref PooledStack<ProjectionFrame> pending, ref HashSet<object>? activeElements)
    {
        var fields = frame.Plan!.Nested;
        for (var index = frame.NextIndex; index < fields.Length; index++)
        {
            ref readonly var field = ref fields[index];
            var mapping = field.Mapping;
            var value = mapping.SourceGetter.Get(frame.Source);
            if (value is null)
            {
                mapping.TargetSetter.Set(frame.Target!, null);
                continue;
            }

            var depth = CheckDepth(frame.Depth + 1);
            if (field.Kind is ProjectionKind.NestedObject or ProjectionKind.WholeObject)
            {
                var child = mapping.CreateNestedTarget!();
                mapping.TargetSetter.Set(frame.Target!, child);
                var plan = GetProjectionPlan(field.Children!, value.GetType(), mapping.TargetSetter.Property.PropertyType);
                plan.Copier.Copy(value, child);
                if (plan.IsFlat)
                    continue;

                var tracked = field.Kind == ProjectionKind.WholeObject;
                if (tracked)
                    TrackForCycles(ref activeElements, value);
                frame.NextIndex = index + 1;
                pending.Push(ProjectionFrame.ForObject(value, child, plan, depth, tracked));
                return true;
            }

            var wholeGraph = field.Kind == ProjectionKind.WholeCollection;
            var target = frame.Target;
            frame.NextIndex = index + 1;
            pending.Push(ProjectionFrame.ForCollection(value, mapping.CollectionProjection!, field.Children!,
                target, mapping.TargetSetter, depth, wholeGraph));
            return true;
        }

        return false;
    }

    /// <summary>Projects the remaining elements of a collection frame; returns true after pushing a frame for an element.</summary>
    private bool AdvanceCollection(ref ProjectionFrame frame, ref PooledStack<ProjectionFrame> pending, ref HashSet<object>? activeElements)
    {
        var projection = frame.Projection!;
        while (frame.Cursor.MoveNext(frame.Source, out var element))
        {
            if (element is null)
            {
                frame.Buffer!.Add(null);
                continue;
            }

            var output = projection.CreateElement();
            frame.Buffer!.Add(output);
            var elementType = element.GetType();
            if (elementType != frame.ElementSourceType)
            {
                frame.ElementPlan = GetProjectionPlan(frame.Scope!, elementType, projection.TargetElementType);
                frame.ElementSourceType = elementType;
            }

            frame.ElementPlan!.Copier.Copy(element, output);
            if (frame.ElementPlan.IsFlat)
                continue;

            if (frame.WholeGraph)
                TrackForCycles(ref activeElements, element);

            var plan = frame.ElementPlan;
            var depth = CheckDepth(frame.Depth + 1);
            var tracked = frame.WholeGraph;
            pending.Push(ProjectionFrame.ForObject(element, output, plan, depth, tracked));
            return true;
        }

        return false;
    }

    /// <summary>Marks an object whose fields are projected whole; meeting it again before it completes is a cycle.</summary>
    private static void TrackForCycles(ref HashSet<object>? activeElements, object value)
    {
        activeElements ??= new HashSet<object>(ReferenceEqualityComparer.Instance);
        if (!activeElements.Add(value))
            throw new InvalidOperationException("A cycle was found while projecting whole objects or collections. Select nested fields explicitly or register a converter.");
    }

    private int CheckDepth(int depth)
    {
        if (depth > _options.MaxDepth)
            throw new InvalidOperationException($"The selection is nested deeper than the maximum depth of {_options.MaxDepth}. Raise {nameof(FieldSelectorOptions)}.{nameof(FieldSelectorOptions.MaxDepth)} if this is intended.");
        return depth;
    }

    /// <summary>One unit of pending work: either an object whose fields are being mapped or a collection being projected.</summary>
    private struct ProjectionFrame
    {
        public object Source;
        public object? Target;
        public int Depth;
        public int NextIndex;

        // Object frames
        public ProjectionPlan? Plan;
        public bool TrackedForCycles;

        // Collection frames
        public CollectionProjection? Projection;
        public SelectionScope? Scope;
        public IPropertySetter? Setter;
        public IList? Buffer;
        public SequenceCursor Cursor;
        public Type? ElementSourceType;
        public ProjectionPlan? ElementPlan;
        public bool WholeGraph;

        public readonly bool IsCollection => Projection is not null;

        public static ProjectionFrame ForObject(object source, object target, ProjectionPlan plan, int depth, bool trackedForCycles)
            => new() { Source = source, Target = target, Plan = plan, Depth = depth, TrackedForCycles = trackedForCycles };

        public static ProjectionFrame ForCollection(object source, CollectionProjection projection, SelectionScope scope,
            object? owner, IPropertySetter? setter, int depth, bool wholeGraph)
            => FromNormalized(SequenceCursor.Normalize(source), projection, scope, owner, setter, depth, wholeGraph);

        private static ProjectionFrame FromNormalized(object source, CollectionProjection projection, SelectionScope scope,
            object? owner, IPropertySetter? setter, int depth, bool wholeGraph)
            => new()
            {
                Source = source,
                Target = owner,
                Projection = projection,
                Scope = scope,
                Setter = setter,
                Depth = depth,
                WholeGraph = wholeGraph,
                Buffer = projection.CreateBuffer(source is ICollection collection ? collection.Count : 0),
            };
    }
}
