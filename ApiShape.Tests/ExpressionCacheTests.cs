namespace ApiShape.Tests;

/// <summary>A full expression cache drops expressions that are not in use, and keeps the ones that are.</summary>
public class ExpressionCacheTests
{
    [Fact]
    public void New_expressions_are_cached_after_the_cache_filled_up()
    {
        var selector = new FieldSelector(new FieldSelectorOptions { MaxCachedExpressions = 16 });
        Fill(selector, 0, 100);

        selector.ValidateFieldExpression("Id,Name");

        Assert.True(selector.IsExpressionCached("Id,Name"));
        Assert.Equal(16, selector.CachedExpressionCount);
    }

    [Fact]
    public void An_expression_in_use_survives_a_flood_of_others()
    {
        var selector = new FieldSelector(new FieldSelectorOptions { MaxCachedExpressions = 16 });
        selector.ValidateFieldExpression("Id,Name");
        for (var i = 0; i < 1000; i++)
        {
            selector.ValidateFieldExpression("Id,Name");
            Assert.True(selector.IsExpressionCached("Id,Name"));
            Fill(selector, i * 8, 8);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(64)]
    public void Concurrent_use_never_exceeds_the_limit(int limit)
    {
        var selector = new FieldSelector(new FieldSelectorOptions { MaxCachedExpressions = limit });
        Parallel.For(0, 20_000, i =>
        {
            selector.ValidateFieldExpression($"Field{i % 300}");
            Assert.InRange(selector.CachedExpressionCount, 0, limit);
        });
        Assert.Equal(limit, selector.CachedExpressionCount);
    }

    private static void Fill(FieldSelector selector, int start, int count)
    {
        for (var i = start; i < start + count; i++)
            selector.ValidateFieldExpression($"Unknown{i}");
    }
}
