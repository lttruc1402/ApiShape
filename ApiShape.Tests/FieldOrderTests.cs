using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ApiShape.Tests;

/// <summary>
/// Whole-type selections (|i) follow declaration order, never a hash order: the same data must produce the same bytes
/// on every process, since string hashes are randomized per process.
/// </summary>
public class FieldOrderTests
{
    public static TheoryData<string> WholeTypeExpressions => ["|i", "Name,Tags|i", "Child[Code]|i"];

    [Theory]
    [MemberData(nameof(WholeTypeExpressions))]
    public void Json_of_a_whole_type_matches_the_serializer_exactly(string fields)
    {
        foreach (var options in new[] { new JsonSerializerOptions(), new JsonSerializerOptions(JsonSerializerDefaults.Web) })
        {
            var selector = new FieldSelector();
            var source = OrderSource.Create();
            var expected = JsonSerializer.Serialize(selector.Select<OrderSource, OrderDto>(source, fields), options);

            // Hot plans switch to compiled writers; both must keep the order. Excluded fields are not written at all,
            // while the serializer writes every DTO property, so the output must be the serializer's in its order,
            // minus the excluded keys.
            for (var i = 0; i < 100; i++)
            {
                var actual = Json(selector, source, fields, options);
                if (fields == "|i")
                    Assert.Equal(expected, actual);
                else
                    AssertOrderedSubset(JsonNode.Parse(expected), JsonNode.Parse(actual), fields);
            }
        }
    }

    [Fact]
    public void Large_types_keep_declaration_order()
    {
        // Frozen lookups keep insertion order for a handful of keys and hash order beyond that: this type has 23.
        var selectorOptions = new FieldSelectorOptions();
        selectorOptions.AddConverter<DayOfWeek, string>(day => day.ToString());
        var selector = new FieldSelector(selectorOptions);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var source = WriterSource.Create();
        var expected = JsonSerializer.Serialize(selector.Select<WriterSource, WriterDto>(source, "|i"), options);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            selector.WriteJson<WriterSource, WriterDto>(writer, source, "|i", options);
        Assert.Equal(expected, Encoding.UTF8.GetString(stream.ToArray()));

        Assert.Equal(typeof(WriterSource).GetProperties().Select(property => property.Name), selector.Select(source, "|i").Keys);
    }

    [Fact]
    public void Dictionary_of_a_whole_type_follows_declaration_order()
    {
        var selector = new FieldSelector();
        var expected = typeof(OrderSource).GetProperties().Select(property => property.Name).Distinct().ToArray();
        for (var i = 0; i < 100; i++)
            Assert.Equal(expected, selector.Select(OrderSource.Create(), "|i").Keys);
    }

    [Fact]
    public void Dictionary_exclusions_keep_the_remaining_order()
    {
        var keys = new FieldSelector().Select(OrderSource.Create(), "Name,Tags|i").Keys;
        Assert.Equal(typeof(OrderSource).GetProperties().Select(property => property.Name).Distinct().Except(["Name", "Tags"]), keys);
    }

    [Fact]
    public void Listed_fields_keep_the_listed_order()
    {
        var selector = new FieldSelector();
        Assert.Equal(["Tags", "Id", "Name"], selector.Select(OrderSource.Create(), "Tags,Id,Name").Keys);
        Assert.Equal("""{"Tags":["a"],"Id":1,"Name":"n"}""", Json(selector, OrderSource.Create(), "Tags,Id,Name", new JsonSerializerOptions()));
    }

    private static void AssertOrderedSubset(JsonNode? expected, JsonNode? actual, string context)
    {
        switch (expected, actual)
        {
            case (JsonObject expectedObject, JsonObject actualObject):
                var expectedKeys = expectedObject.Select(property => property.Key).Where(actualObject.ContainsKey).ToArray();
                Assert.Equal(expectedKeys, actualObject.Select(property => property.Key).ToArray());
                foreach (var (key, value) in actualObject)
                    AssertOrderedSubset(expectedObject[key], value, context);
                break;
            case (JsonArray expectedArray, JsonArray actualArray):
                Assert.Equal(expectedArray.Count, actualArray.Count);
                for (var index = 0; index < actualArray.Count; index++)
                    AssertOrderedSubset(expectedArray[index], actualArray[index], context);
                break;
            default:
                Assert.True(JsonNode.DeepEquals(expected, actual), $"{context}: {expected?.ToJsonString()} != {actual?.ToJsonString()}");
                break;
        }
    }

    private static string Json(FieldSelector selector, OrderSource source, string fields, JsonSerializerOptions options)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            selector.WriteJson<OrderSource, OrderDto>(writer, source, fields, options);
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}

public class OrderSourceBase
{
    public string BaseFirst { get; set; } = "b1";
    public virtual int Virtual { get; set; }
    public int Hidden { get; set; }
    public string BaseLast { get; set; } = "b2";
}

public class OrderSource : OrderSourceBase
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public override int Virtual { get; set; }
    public new string Hidden { get; set; } = "";
    public int Zulu { get; set; }
    public int Alpha { get; set; }
    public List<string> Tags { get; set; } = [];
    public OrderChild Child { get; set; } = new();
    public decimal Total { get; set; }

    public static OrderSource Create() => new()
    {
        Id = 1, Name = "n", Virtual = 2, Hidden = "h", Zulu = 26, Alpha = 1, Tags = ["a"], Total = 9.5m,
        Child = new OrderChild { Code = "c", Size = 3, Note = "x" },
    };
}

public class OrderChild
{
    public string Code { get; set; } = "";
    public int Size { get; set; }
    public string Note { get; set; } = "";
}

public class OrderDtoBase
{
    public string? BaseFirst { get; set; }
    public virtual int Virtual { get; set; }
    public int Hidden { get; set; }
    public string? BaseLast { get; set; }
}

public class OrderDto : OrderDtoBase
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public override int Virtual { get; set; }
    public new string? Hidden { get; set; }
    public int Zulu { get; set; }

    [JsonPropertyOrder(-1)]
    public int Alpha { get; set; }

    public List<string>? Tags { get; set; }
    public OrderChildDto? Child { get; set; }
    public decimal Total { get; set; }
}

public class OrderChildDto
{
    public string? Note { get; set; }

    [JsonPropertyOrder(1)]
    public string? Code { get; set; }

    public int Size { get; set; }
}
