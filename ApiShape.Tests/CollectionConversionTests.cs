using System.Collections.Concurrent;

namespace ApiShape.Tests;

public class CollectionConversionTests
{
    private readonly FieldSelector _copying = new(new FieldSelectorOptions { CopyCollections = true });
    private readonly FieldSelector _selector = new();

    [Fact]
    public void Copied_stacks_keep_their_order()
    {
        var source = new Stack<int>();
        source.Push(1);
        source.Push(2);
        source.Push(3);

        var copy = Convert<Stack<int>, Stack<int>>(_copying, source);
        Assert.NotSame(source, copy);
        Assert.Equal([3, 2, 1], copy);
    }

    [Fact]
    public void Sequences_become_stacks_in_push_order()
        => Assert.Equal([3, 2, 1], Convert<List<int>, Stack<int>>(_selector, [1, 2, 3]));

    [Fact]
    public void Sequences_are_copied_into_each_supported_shape()
    {
        List<int> source = [1, 2, 3];
        Assert.Equal(source, Convert<List<int>, int[]>(_selector, source));
        Assert.Equal(source, Convert<List<int>, Queue<int>>(_selector, source));
        Assert.Equal(source, Convert<List<int>, ConcurrentQueue<int>>(_selector, source));
        Assert.Equal(source, Convert<List<int>, Memory<int>>(_selector, source).ToArray());
        Assert.Equal(source, Convert<List<int>, ReadOnlyMemory<int>>(_selector, source).ToArray());
        Assert.Equal(source, Convert<int[], List<int>>(_selector, [1, 2, 3]));
        Assert.Equal(source, Convert<Queue<int>, IList<int>>(_selector, new Queue<int>(source)));
        Assert.Equal(source, Convert<Memory<int>, int[]>(_selector, new[] { 1, 2, 3 }.AsMemory()));
    }

    [Fact]
    public void Copying_collections_creates_new_instances()
    {
        List<int> list = [1, 2];
        var copy = Convert<List<int>, List<int>>(_copying, list);
        Assert.NotSame(list, copy);
        Assert.Equal(list, copy);

        IEnumerable<int> sequence = new[] { 1, 2 };
        var copiedSequence = Convert<IEnumerable<int>, IEnumerable<int>>(_copying, sequence);
        Assert.NotSame(sequence, copiedSequence);
        Assert.Equal(sequence, copiedSequence);

        var queue = new Queue<int>([1, 2]);
        Assert.Equal(queue, Convert<Queue<int>, Queue<int>>(_copying, queue));
    }

    private static TTarget Convert<TSource, TTarget>(FieldSelector selector, TSource value)
        => selector.Select<Holder<TSource>, Holder<TTarget>>(new Holder<TSource> { Value = value }, "Value").Value;

    public class Holder<T>
    {
        public T Value { get; set; } = default!;
    }
}
