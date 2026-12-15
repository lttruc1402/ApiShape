using System.Collections;
using System.Collections.Immutable;

namespace ApiShape.Internal;

/// <summary>
/// Walks a collection's items without boxing a struct enumerator: arrays of references and lists are read by index,
/// anything else through its enumerator. Lives inside executor frames and is advanced through a <c>ref</c>.
/// </summary>
internal struct SequenceCursor
{
    private static readonly ConcurrentDictionary<Type, Func<object, bool>?> DefaultChecks = new();

    /// <summary>
    /// The collection to walk for <paramref name="source"/>: a default (uninitialized) <see cref="ImmutableArray{T}"/>
    /// reads as empty instead of throwing.
    /// </summary>
    public static object Normalize(object source)
    {
        var type = source.GetType();
        if (!type.IsValueType)
            return source;

        var isDefault = DefaultChecks.GetOrAdd(type, static type =>
            type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>)
                ? typeof(SequenceCursor).GetMethod(nameof(IsDefaultImmutableArray), BindingFlags.NonPublic | BindingFlags.Static)!
                    .MakeGenericMethod(type.GenericTypeArguments[0])
                    .CreateDelegate<Func<object, bool>>()
                : null);
        return isDefault is not null && isDefault(source) ? Array.Empty<object>() : source;
    }

    private static bool IsDefaultImmutableArray<T>(object source) => ((ImmutableArray<T>)source).IsDefault;

    private object[]? _array;
    private IList? _list;
    private IEnumerator? _enumerator;
    private int _index;
    private bool _started;

    public bool MoveNext(object source, out object? current)
    {
        if (!_started)
            Start(source);

        if (_array is not null)
        {
            if (_index < _array.Length)
            {
                current = _array[_index++];
                return true;
            }
        }
        else if (_list is not null)
        {
            if (_index < _list.Count)
            {
                current = _list[_index++];
                return true;
            }
        }
        else if (_enumerator!.MoveNext())
        {
            current = _enumerator.Current;
            return true;
        }

        current = null;
        return false;
    }

    private void Start(object source)
    {
        _started = true;
        // Arrays of reference types are covariant with object[]; value-type arrays and other lists go through IList.
        if (source is object[] array)
            _array = array;
        else if (source is IList list)
            _list = list;
        else
            _enumerator = ((IEnumerable)source).GetEnumerator();
    }

    public readonly void Dispose() => (_enumerator as IDisposable)?.Dispose();
}
