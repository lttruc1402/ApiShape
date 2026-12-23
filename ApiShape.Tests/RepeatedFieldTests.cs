using System.Text;
using System.Text.Json;

namespace ApiShape.Tests;

/// <summary>A field named more than once is selected once, with everything its mentions ask for.</summary>
public class RepeatedFieldTests
{
    [Theory]
    [InlineData("Id,Id", """{"Id":1}""")]
    [InlineData("Id,Name,Id", """{"Id":1,"Name":"n"}""")]
    [InlineData("Child[Code],Child[Size]", """{"Child":{"Code":"c","Size":3}}""")]
    [InlineData("Child[Code,Size],Id,Child[Size,Note]", """{"Child":{"Code":"c","Size":3,"Note":"x"},"Id":1}""")]
    // The whole field wins over a part of it, in either order.
    [InlineData("Child,Child[Code]", """{"Child":{"Note":"x","Size":3,"Code":"c"}}""")]
    [InlineData("Child[Code],Child", """{"Child":{"Note":"x","Size":3,"Code":"c"}}""")]
    [InlineData("Child[Code],Child[]", """{"Child":{"Note":"x","Size":3,"Code":"c"}}""")]
    public void Json_has_each_key_once(string fields, string expected)
        => Assert.Equal(expected, Json(fields));

    [Theory]
    [InlineData("Child[Code],Child[Size]|i", new[] { "Note" })]
    [InlineData("Child[Code],Child[Size],Child[Code]|i", new[] { "Note" })]
    public void Exclusions_add_up(string fields, string[] expectedChildKeys)
    {
        using var json = JsonDocument.Parse(Json(fields));
        Assert.Equal(expectedChildKeys, json.RootElement.GetProperty("Child").EnumerateObject().Select(property => property.Name));
    }

    [Theory]
    [InlineData("Child,Child[Code]|i")]
    [InlineData("Child[Code],Child|i")]
    public void Excluding_the_whole_field_wins(string fields)
    {
        using var json = JsonDocument.Parse(Json(fields));
        Assert.False(json.RootElement.TryGetProperty("Child", out _));
    }

    [Fact]
    public void Dictionaries_and_dtos_merge_too()
    {
        var selector = new FieldSelector();
        var child = Assert.IsType<Dictionary<string, object?>>(selector.Select(OrderSource.Create(), "Child[Code],Child[Size]")["Child"]);
        Assert.Equal(["Code", "Size"], child.Keys);

        var dto = selector.Select<OrderSource, OrderDto>(OrderSource.Create(), "Child[Code],Child[Size]");
        Assert.Equal(("c", 3, null), (dto.Child!.Code, dto.Child.Size, dto.Child.Note));
    }

    [Fact]
    public void Deeply_nested_repeats_do_not_use_the_call_stack()
    {
        const int depth = 100_000;
        var nested = string.Concat(Enumerable.Repeat("Child[", depth)) + "Code" + new string(']', depth);
        new FieldSelector().ValidateFieldExpression($"{nested},{nested}");
    }

    private static string Json(string fields)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            new FieldSelector().WriteJson<OrderSource, OrderDto>(writer, OrderSource.Create(), fields);
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
