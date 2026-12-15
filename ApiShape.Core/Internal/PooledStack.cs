using System.Buffers;
using System.Runtime.CompilerServices;

namespace ApiShape.Internal;

internal ref struct PooledStack<T>
{
    private T[]? _items;
    private int _count;

    public void Push(in T item)
    {
        if (_items is null || _count == _items.Length)
            Grow();

        _items![_count++] = item;
    }

    public readonly int Count => _count;

    /// <summary>The top item by reference. The reference is invalid after the next <see cref="Push"/>, which may move the items.</summary>
    public readonly ref T PeekRef() => ref _items![_count - 1];

    public T Pop()
    {
        var item = _items![_count - 1];
        DiscardTop();
        return item;
    }

    public bool TryPop(out T item)
    {
        if (_count == 0)
        {
            item = default!;
            return false;
        }

        item = _items![_count - 1];
        DiscardTop();
        return true;
    }

    public void DiscardTop()
    {
        _count--;
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            _items![_count] = default!;
    }

    public void Dispose()
    {
        if (_items is { } items)
            Return(items, _count);

        this = default;
    }

    private void Grow()
    {
        var previous = _items;
        T[] items;
        if (previous is null && ThreadCache.Items is { } cached)
        {
            // Taken out while in use, so a nested walk on the same thread rents its own array.
            ThreadCache.Items = null;
            items = cached;
        }
        else
        {
            items = ArrayPool<T>.Shared.Rent(previous is null ? InitialCapacity : checked(previous.Length * 2));
        }

        if (previous is not null)
        {
            previous.AsSpan(0, _count).CopyTo(items);
            Return(previous, _count);
        }

        _items = items;
    }

    private static void Return(T[] items, int count)
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            items.AsSpan(0, count).Clear();

        // Most walks are shallow: one small array per thread is reused, skipping the pool's bookkeeping (~8 ns a walk).
        if (items.Length <= MaxCachedCapacity && ThreadCache.Items is null)
            ThreadCache.Items = items;
        else
            ArrayPool<T>.Shared.Return(items);
    }

    private const int InitialCapacity = 4;
    private const int MaxCachedCapacity = 16;

    private static class ThreadCache
    {
        [ThreadStatic]
        public static T[]? Items;
    }
}
