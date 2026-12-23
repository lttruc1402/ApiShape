using System.Buffers;
using System.Collections;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace ApiShape.Internal;

internal static class CollectionConverterFactory
{
    private const BindingFlags FactoryBindingFlags = BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly MethodInfo SequenceFactory = typeof(CollectionConverterFactory).GetMethod(nameof(CreateSequenceConverter), FactoryBindingFlags)!;
    private static readonly MethodInfo DictionaryFactory = typeof(CollectionConverterFactory).GetMethod(nameof(CreateDictionaryConverter), FactoryBindingFlags)!;
#if !NETSTANDARD2_0
    private static readonly MethodInfo PriorityQueueFactory = typeof(CollectionConverterFactory).GetMethod(nameof(CreatePriorityQueueConverter), FactoryBindingFlags)!;
#endif
    private static readonly MethodInfo ProjectionFactory = typeof(CollectionConverterFactory).GetMethod(nameof(CreateProjection), FactoryBindingFlags)!;

    internal static CollectionProjection? TryCreateProjection(Type inputType, Type outputType)
    {
        var targetElementType = GetEnumerableElementType(outputType);
        if (targetElementType is null || !targetElementType.IsClass || targetElementType.IsAbstract
            || typeof(IEnumerable).IsAssignableFrom(targetElementType) || targetElementType.GetConstructor(Type.EmptyTypes) is null)
        {
            return null;
        }

        var sourceElementType = GetEnumerableElementType(inputType);
        if (sourceElementType is null || sourceElementType.IsValueType || typeof(IEnumerable).IsAssignableFrom(sourceElementType))
            return null;

        var projectedSequenceType = typeof(IEnumerable<>).MakeGenericType(targetElementType);
        if (!TryCreate(projectedSequenceType, outputType, out var materialize))
            return null;

        return (CollectionProjection)ProjectionFactory.MakeGenericMethod(sourceElementType, targetElementType)
            .Invoke(null, [outputType, materialize])!;
    }

    internal static Type? GetEnumerableElementType(Type type)
    {
        if (IsGenericEnumerable(type))
            return type.GetGenericArguments()[0];

        var enumerableTypes = type.GetInterfaces().Where(IsGenericEnumerable).Take(2).ToArray();
        return enumerableTypes.Length == 1 ? enumerableTypes[0].GetGenericArguments()[0] : null;
    }

    private static CollectionProjection CreateProjection<TSource, TTarget>(Type outputType, Func<object, object?> materialize)
        where TTarget : class, new()
    {
        return new(typeof(TTarget),
            capacity => new List<TTarget?>(capacity), outputType == typeof(List<TTarget>) ? buffer => buffer : materialize,
            ObjectFactory.For(typeof(TTarget)));
    }

    internal static bool TryCreate(Type inputType, Type outputType, [NotNullWhen(true)] out Func<object, object?>? factory)
    {
        inputType = Nullable.GetUnderlyingType(inputType) ?? inputType;
        outputType = Nullable.GetUnderlyingType(outputType) ?? outputType;
        factory = null;

        if (outputType.IsSZArray)
        {
            var elementType = outputType.GetElementType()!;
            if (CanReadElements(inputType, elementType))
                factory = BindFactory(SequenceFactory, [elementType], outputType);
        }
        else if (outputType.IsGenericType)
        {
            var typeDefinition = outputType.GetGenericTypeDefinition();
            var typeArguments = outputType.GetGenericArguments();
            if (typeArguments.Length == 1 && CanReadElements(inputType, typeArguments[0]))
                factory = BindFactory(SequenceFactory, typeArguments, typeDefinition);
            else if (typeArguments.Length == 2)
                factory = TryCreatePairConverter(inputType, outputType, typeDefinition, typeArguments);
        }
        else
        {
            factory = TryCreateNonGenericConverter(inputType, outputType);
        }

        return factory is not null;
    }

    private static Func<object, object?>? BindFactory(MethodInfo factory, Type[] typeArguments, Type targetType)
    {
        return (Func<object, object?>?)factory.MakeGenericMethod(typeArguments).Invoke(null, [targetType]);
    }

    private static Func<object, object?>? TryCreatePairConverter(Type inputType, Type outputType, Type typeDefinition, Type[] typeArguments)
    {
#if !NETSTANDARD2_0
        if (typeDefinition == typeof(PriorityQueue<,>))
        {
            var tupleType = typeof(ValueTuple<,>).MakeGenericType(typeArguments);
            if (outputType.IsAssignableFrom(inputType) || CanReadElements(inputType, tupleType))
                return (Func<object, object?>)PriorityQueueFactory.MakeGenericMethod(typeArguments).Invoke(null, null)!;
            return null;
        }
#endif

        var entryType = typeof(KeyValuePair<,>).MakeGenericType(typeArguments);
        if (typeDefinition == typeof(ILookup<,>) || typeDefinition == typeof(Lookup<,>))
        {
            var groupingType = typeof(IGrouping<,>).MakeGenericType(typeArguments);
            if (CanReadElements(inputType, entryType) || CanReadElements(inputType, groupingType))
                return BindFactory(DictionaryFactory, typeArguments, typeDefinition);
            return null;
        }

        if (CanReadElements(inputType, entryType) || CanReadElements(inputType, typeof(DictionaryEntry)))
        {
            return BindFactory(DictionaryFactory, typeArguments, typeDefinition);
        }

        return null;
    }

    private static bool CanReadElements(Type inputType, Type elementType)
    {
        if (typeof(IEnumerable<>).MakeGenericType(elementType).IsAssignableFrom(inputType)
            || inputType == typeof(Memory<>).MakeGenericType(elementType)
            || inputType == typeof(ReadOnlyMemory<>).MakeGenericType(elementType)
            || inputType == typeof(ReadOnlySequence<>).MakeGenericType(elementType))
        {
            return true;
        }

        // Legacy collections expose object-valued items. Generic collections must have compatible elements.
        return typeof(IEnumerable).IsAssignableFrom(inputType)
            && !IsGenericEnumerable(inputType)
            && !inputType.GetInterfaces().Any(IsGenericEnumerable);
    }

    private static bool IsGenericEnumerable(Type type)
        => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>);

    private static IEnumerable<T> ReadElements<T>(object source) => source switch
    {
        ImmutableArray<T> array when array.IsDefault => [],
        IEnumerable<T> items => items,
        Memory<T> memory => MemoryMarshal.ToEnumerable<T>(memory),
        ReadOnlyMemory<T> memory => MemoryMarshal.ToEnumerable(memory),
        ReadOnlySequence<T> sequence => MemoryMarshal.ToEnumerable<T>(sequence.ToArray()),
        _ => ((IEnumerable)source).Cast<T>()
    };

    private static Func<object, object?>? CreateSequenceConverter<T>(Type targetType)
    {
        Func<IEnumerable<T>, object>? convert = targetType switch
        {
            var type when type == typeof(T[]) => items => items.ToArray(),
            var type when type == typeof(Memory<>) => items => new Memory<T>(items.ToArray()),
            var type when type == typeof(ReadOnlyMemory<>) => items => new ReadOnlyMemory<T>(items.ToArray()),
            var type when type == typeof(ArraySegment<>) => items => new ArraySegment<T>(items.ToArray()),
            var type when type == typeof(ReadOnlySequence<>) => items => new ReadOnlySequence<T>(items.ToArray()),
            var type when type == typeof(List<>) || type == typeof(IEnumerable<>) || type == typeof(IList<>)
                || type == typeof(ICollection<>) || type == typeof(IReadOnlyCollection<>) || type == typeof(IReadOnlyList<>)
                => items => new List<T>(items),
            var type when type == typeof(LinkedList<>) => items => new LinkedList<T>(items),
            var type when type == typeof(Collection<>) => items => new Collection<T>(items.ToList()),
            var type when type == typeof(ReadOnlyCollection<>) => items => items.ToList().AsReadOnly(),
            var type when type == typeof(ObservableCollection<>) => items => new ObservableCollection<T>(items),
            var type when type == typeof(ReadOnlyObservableCollection<>)
                => items => new ReadOnlyObservableCollection<T>(new ObservableCollection<T>(items)),
            var type when type == typeof(System.ComponentModel.BindingList<>)
                => items => new System.ComponentModel.BindingList<T>(items.ToList()),
            var type when type == typeof(Queue<>) => items => new Queue<T>(items),
            var type when type == typeof(Stack<>) => items => new Stack<T>(InStackInsertionOrder(items)),
            var type when type == typeof(ConcurrentQueue<>) || type == typeof(IProducerConsumerCollection<>)
                => items => new ConcurrentQueue<T>(items),
            var type when type == typeof(ConcurrentStack<>) => items => new ConcurrentStack<T>(InStackInsertionOrder(items)),
            var type when type == typeof(ConcurrentBag<>) => items => new ConcurrentBag<T>(items),
            var type when type == typeof(BlockingCollection<>) => items => new BlockingCollection<T>(new ConcurrentQueue<T>(items)),
#if NETSTANDARD2_0
            var type when type == typeof(HashSet<>) || type == typeof(ISet<>)
#else
            var type when type == typeof(HashSet<>) || type == typeof(ISet<>) || type == typeof(IReadOnlySet<>)
#endif
                => items => new HashSet<T>(items, GetSetEqualityComparer(items)),
            var type when type == typeof(SortedSet<>) => items => new SortedSet<T>(items, GetSetOrderComparer(items)),
#if NET9_0_OR_GREATER
            var type when type == typeof(ReadOnlySet<>) => items => new ReadOnlySet<T>(new HashSet<T>(items, GetSetEqualityComparer(items))),
#endif
            var type when type == typeof(FrozenSet<>) => items => items.ToFrozenSet(GetSetEqualityComparer(items)),
            var type when type == typeof(ImmutableArray<>) => items => items.ToImmutableArray(),
            var type when type == typeof(ImmutableList<>) || type == typeof(IImmutableList<>) => items => items.ToImmutableList(),
            var type when type == typeof(ImmutableHashSet<>) || type == typeof(IImmutableSet<>) => items => items.ToImmutableHashSet(GetSetEqualityComparer(items)),
            var type when type == typeof(ImmutableSortedSet<>) => items => items.ToImmutableSortedSet(GetSetOrderComparer(items)),
            var type when type == typeof(ImmutableQueue<>) || type == typeof(IImmutableQueue<>) => items => ImmutableQueue.CreateRange(items),
            var type when type == typeof(ImmutableStack<>) || type == typeof(IImmutableStack<>) => items => ImmutableStack.CreateRange(InStackInsertionOrder(items)),
            _ => null
        };

        return convert is null ? null : source => convert(ReadElements<T>(source));
    }

    private static IEnumerable<T> InStackInsertionOrder<T>(IEnumerable<T> items)
    {
        // A stack enumerates from the top, while constructors consume items in push order.
        return items is Stack<T> or ConcurrentStack<T> or IImmutableStack<T> ? items.Reverse() : items;
    }

    private static IEqualityComparer<T>? GetSetEqualityComparer<T>(IEnumerable<T> items) => items switch
    {
        HashSet<T> set => set.Comparer,
        SortedSet<T> set => set.Comparer as IEqualityComparer<T>,
        FrozenSet<T> set => set.Comparer,
        ImmutableHashSet<T> set => set.KeyComparer,
        ImmutableSortedSet<T> set => set.KeyComparer as IEqualityComparer<T>,
        _ => null
    };

    private static IComparer<T>? GetSetOrderComparer<T>(IEnumerable<T> items) => items switch
    {
        SortedSet<T> set => set.Comparer,
        ImmutableSortedSet<T> set => set.KeyComparer,
        _ => GetSetEqualityComparer(items) as IComparer<T>
    };

    private static Func<object, object?>? CreateDictionaryConverter<TKey, TValue>(Type targetType) where TKey : notnull
    {
        if (targetType == typeof(ILookup<,>) || targetType == typeof(Lookup<,>))
            return source => CreateLookup<TKey, TValue>(source);

        Func<IEnumerable<KeyValuePair<TKey, TValue>>, object>? convert = targetType switch
        {
            var type when type == typeof(Dictionary<,>) || type == typeof(IDictionary<,>) || type == typeof(IReadOnlyDictionary<,>)
                => entries => NewDictionary(entries, GetKeyEqualityComparer(entries)),
#if NET9_0_OR_GREATER
            var type when type == typeof(OrderedDictionary<,>) => entries => new OrderedDictionary<TKey, TValue>(entries, GetKeyEqualityComparer(entries)),
#endif
            var type when type == typeof(ConcurrentDictionary<,>) => entries => new ConcurrentDictionary<TKey, TValue>(entries, GetKeyEqualityComparer(entries)),
            var type when type == typeof(SortedDictionary<,>) => entries => AddEntries(new SortedDictionary<TKey, TValue>(GetKeyOrderComparer(entries)), entries),
            var type when type == typeof(SortedList<,>) => entries => AddEntries(new SortedList<TKey, TValue>(GetKeyOrderComparer(entries)), entries),
            var type when type == typeof(ReadOnlyDictionary<,>)
                => entries => new ReadOnlyDictionary<TKey, TValue>(NewDictionary(entries, GetKeyEqualityComparer(entries))),
            var type when type == typeof(ImmutableDictionary<,>) || type == typeof(IImmutableDictionary<,>)
                => entries => entries.ToImmutableDictionary(GetKeyEqualityComparer(entries), (entries as ImmutableDictionary<TKey, TValue>)?.ValueComparer),
            var type when type == typeof(ImmutableSortedDictionary<,>)
                => entries => entries.ToImmutableSortedDictionary(GetKeyOrderComparer(entries), (entries as ImmutableSortedDictionary<TKey, TValue>)?.ValueComparer),
            var type when type == typeof(FrozenDictionary<,>)
                => entries => entries.ToFrozenDictionary(GetKeyEqualityComparer(entries)),
            _ => null
        };

        return convert is null ? null : source => convert(ReadEntries<TKey, TValue>(source));
    }

    private static Dictionary<TKey, TValue> NewDictionary<TKey, TValue>(IEnumerable<KeyValuePair<TKey, TValue>> entries, IEqualityComparer<TKey>? comparer)
        where TKey : notnull
#if NETSTANDARD2_0
    {
        var dictionary = new Dictionary<TKey, TValue>(comparer);
        foreach (var entry in entries)
            dictionary.Add(entry.Key, entry.Value);
        return dictionary;
    }
#else
        => new(entries, comparer);
#endif

    private static IDictionary<TKey, TValue> AddEntries<TKey, TValue>(IDictionary<TKey, TValue> dictionary, IEnumerable<KeyValuePair<TKey, TValue>> entries)
    {
        foreach (var entry in entries)
            dictionary.Add(entry.Key, entry.Value);
        return dictionary;
    }

    private static Lookup<TKey, TValue> CreateLookup<TKey, TValue>(object source) where TKey : notnull
    {
        if (source is Lookup<TKey, TValue> lookup)
            return lookup;
        var entries = source is IEnumerable<IGrouping<TKey, TValue>> groups
            ? groups.SelectMany(group => group.Select(value => new KeyValuePair<TKey, TValue>(group.Key, value)))
            : ReadEntries<TKey, TValue>(source);
        return (Lookup<TKey, TValue>)entries.ToLookup(entry => entry.Key, entry => entry.Value, GetKeyEqualityComparer(entries));
    }

    private static IEnumerable<KeyValuePair<TKey, TValue>> ReadEntries<TKey, TValue>(object source)
    {
        if (source is IEnumerable<KeyValuePair<TKey, TValue>> entries)
            return ReadElements<KeyValuePair<TKey, TValue>>(entries);
        if (source is IDictionary or StringDictionary or IEnumerable<DictionaryEntry>)
            return ReadLegacyEntries(source).Select(entry => new KeyValuePair<TKey, TValue>((TKey)entry.Key, (TValue)entry.Value!));
        return ReadElements<KeyValuePair<TKey, TValue>>(source);
    }

    private static IEqualityComparer<TKey>? GetKeyEqualityComparer<TKey, TValue>(IEnumerable<KeyValuePair<TKey, TValue>> entries) where TKey : notnull
        => entries switch
        {
            Dictionary<TKey, TValue> dictionary => dictionary.Comparer,
#if NET9_0_OR_GREATER
            OrderedDictionary<TKey, TValue> dictionary => dictionary.Comparer,
#endif
#if !NETSTANDARD2_0
            ConcurrentDictionary<TKey, TValue> dictionary => dictionary.Comparer,
#endif
            SortedDictionary<TKey, TValue> dictionary => dictionary.Comparer as IEqualityComparer<TKey>,
            SortedList<TKey, TValue> dictionary => dictionary.Comparer as IEqualityComparer<TKey>,
            ImmutableDictionary<TKey, TValue> dictionary => dictionary.KeyComparer,
            ImmutableSortedDictionary<TKey, TValue> dictionary => dictionary.KeyComparer as IEqualityComparer<TKey>,
            FrozenDictionary<TKey, TValue> dictionary => dictionary.Comparer,
            _ => null
        };

    private static IComparer<TKey>? GetKeyOrderComparer<TKey, TValue>(IEnumerable<KeyValuePair<TKey, TValue>> entries) where TKey : notnull
        => entries switch
        {
            SortedDictionary<TKey, TValue> dictionary => dictionary.Comparer,
            SortedList<TKey, TValue> dictionary => dictionary.Comparer,
            ImmutableSortedDictionary<TKey, TValue> dictionary => dictionary.KeyComparer,
            _ => GetKeyEqualityComparer(entries) as IComparer<TKey>
        };

#if !NETSTANDARD2_0
    private static Func<object, object?> CreatePriorityQueueConverter<TElement, TPriority>()
        => source => source is PriorityQueue<TElement, TPriority> queue
            ? new PriorityQueue<TElement, TPriority>(queue.UnorderedItems, queue.Comparer)
            : new PriorityQueue<TElement, TPriority>(ReadElements<(TElement, TPriority)>(source));
#endif

    private static Func<object, object?>? TryCreateNonGenericConverter(Type inputType, Type outputType)
    {
        if (outputType == typeof(NameValueCollection) && typeof(NameValueCollection).IsAssignableFrom(inputType))
            return source => new NameValueCollection((NameValueCollection)source);

        if (outputType == typeof(BitArray) && CanReadElements(inputType, typeof(bool)))
            return source => new BitArray(ReadElements<bool>(source).ToArray());
        if (outputType == typeof(StringDictionary)
            && (CanReadElements(inputType, typeof(KeyValuePair<string, string>)) || CanReadElements(inputType, typeof(DictionaryEntry))))
        {
            return source =>
            {
                StringDictionary dictionary = new();
                foreach (var entry in ReadEntries<string, string?>(source))
                    dictionary.Add(entry.Key, entry.Value);
                return dictionary;
            };
        }
        if (outputType == typeof(StringCollection) && CanReadElements(inputType, typeof(string)))
            return source =>
            {
                StringCollection collection = new();
                collection.AddRange(ReadElements<string>(source).ToArray());
                return collection;
            };

        if (outputType == typeof(IDictionary) || outputType == typeof(Hashtable)
            || outputType == typeof(SortedList) || outputType == typeof(OrderedDictionary)
            || outputType == typeof(ListDictionary) || outputType == typeof(HybridDictionary))
        {
            if (typeof(IDictionary).IsAssignableFrom(inputType) || CanReadElements(inputType, typeof(DictionaryEntry)))
                return source => CopyLegacyDictionary(source, outputType);
            return null;
        }

        if (!typeof(IEnumerable).IsAssignableFrom(inputType))
            return null;

        if (outputType == typeof(Array))
            return source => source is Array array ? array.Clone() : ((IEnumerable)source).Cast<object?>().ToArray();
        if (outputType == typeof(ArrayList) || outputType == typeof(IList)
            || outputType == typeof(ICollection) || outputType == typeof(IEnumerable))
            return source => new ArrayList(((IEnumerable)source).Cast<object?>().ToArray());
        if (outputType == typeof(Queue))
            return source => source is Queue queue ? queue.Clone() : new Queue(((IEnumerable)source).Cast<object?>().ToArray());
        if (outputType == typeof(Stack))
            return source => source is Stack stack ? stack.Clone() : new Stack(((IEnumerable)source).Cast<object?>().ToArray());
        return null;
    }

    private static IDictionary CopyLegacyDictionary(object source, Type targetType)
    {
        if (source is Hashtable hashtable && (targetType == typeof(Hashtable) || targetType == typeof(IDictionary)))
            return (Hashtable)hashtable.Clone();
        if (source is SortedList sortedList && targetType == typeof(SortedList))
            return (SortedList)sortedList.Clone();

        IDictionary dictionary = targetType switch
        {
            var type when type == typeof(SortedList) => new SortedList(),
            var type when type == typeof(OrderedDictionary) => new OrderedDictionary(),
            var type when type == typeof(ListDictionary) => new ListDictionary(),
            var type when type == typeof(HybridDictionary) => new HybridDictionary(),
            _ => new Hashtable()
        };

        foreach (var entry in ReadLegacyEntries(source))
            dictionary.Add(entry.Key, entry.Value);
        return dictionary;
    }

    private static IEnumerable<DictionaryEntry> ReadLegacyEntries(object source)
    {
        if (source is not IDictionary dictionary)
        {
            foreach (var entry in ReadElements<DictionaryEntry>(source))
                yield return entry;
            yield break;
        }

        // IDictionary.GetEnumerator exposes DictionaryEntry even when IEnumerable.GetEnumerator does not.
        var enumerator = dictionary.GetEnumerator();
        try
        {
            while (enumerator.MoveNext())
                yield return enumerator.Entry;
        }
        finally
        {
            (enumerator as IDisposable)?.Dispose();
        }
    }
}
