using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ApiShape.Tests;

/// <summary>
/// The writer must produce what projecting into the DTO and serializing it would, restricted to the selected fields.
/// </summary>
public class JsonWriterTests
{
    private readonly FieldSelector _selector = new();

    private static readonly JsonSerializerOptions WebOptions = new(JsonSerializerDefaults.Web);

    private static Order CreateOrder() => new()
    {
        Id = 7,
        Code = "A<1>",
        Total = 12.50m,
        Ratio = 0.25,
        Paid = true,
        Discount = null,
        Points = 3,
        Key = Guid.Parse("6f9619ff-8b86-d011-b42d-00cf4fc964ff"),
        PlacedAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
        UpdatedAt = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(7)),
        Status = OrderStatus.Paid,
        Note = null,
        Secret = "hidden",
        Tags = ["x", "y"],
        Customer = new Customer { Name = "an", Email = "an@x" },
        Lines =
        [
            new Line { Sku = "a", Quantity = 1, Children = [new Line { Sku = "a.1", Quantity = 5 }] },
            null,
            new SpecialLine { Sku = "b", Quantity = 2, Note = "gift" },
        ],
    };

    private string Write<TSource, TTarget>(TSource source, string expression, JsonSerializerOptions? options = null)
        where TSource : notnull
        where TTarget : class, new()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
            _selector.WriteJson<TSource, TTarget>(writer, source, expression, options);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private string Expected<TSource, TTarget>(TSource source, string expression, JsonSerializerOptions? options = null)
        where TSource : notnull
        where TTarget : class, new()
        => JsonSerializer.Serialize(_selector.Select<TSource, TTarget>(source, expression), options ?? JsonSerializerOptions.Default);

    /// <summary>Every value the writer produced equals the DTO serialization; the writer may leave out unselected fields.</summary>
    private static void AssertSubsetOf(string expectedJson, string actualJson)
        => AssertSubsetOf(JsonNode.Parse(expectedJson), JsonNode.Parse(actualJson), "$");

    private static void AssertSubsetOf(JsonNode? expected, JsonNode? actual, string path)
    {
        switch (actual)
        {
            case JsonObject actualObject:
                var expectedObject = Assert.IsType<JsonObject>(expected);
                foreach (var (name, value) in actualObject)
                {
                    Assert.True(expectedObject.ContainsKey(name), $"{path}.{name} is not in the DTO output");
                    AssertSubsetOf(expectedObject[name], value, $"{path}.{name}");
                }
                break;
            case JsonArray actualArray:
                var expectedArray = Assert.IsType<JsonArray>(expected);
                Assert.Equal(expectedArray.Count, actualArray.Count);
                for (var index = 0; index < actualArray.Count; index++)
                    AssertSubsetOf(expectedArray[index], actualArray[index], $"{path}[{index}]");
                break;
            default:
                Assert.True(JsonNode.DeepEquals(expected, actual), $"{path}: expected {expected?.ToJsonString()}, got {actual?.ToJsonString()}");
                break;
        }
    }

    private static string[] Keys(string json) => [.. JsonNode.Parse(json)!.AsObject().Select(property => property.Key)];

    [Theory]
    [InlineData("Id,Code,Total,Ratio,Paid,Discount,Points,Key,PlacedAt,UpdatedAt,Status,Note,Tags")]
    [InlineData("Id,Customer[Name],Lines[Sku,Note]")]
    [InlineData("Lines[Sku,Children[Quantity]]")]
    [InlineData("Lines")]
    [InlineData("Code,Customer[Name],Lines[Quantity]|i")]
    [InlineData("Customer")]
    public void Output_matches_the_serialized_dto(string expression)
    {
        var order = CreateOrder();
        AssertSubsetOf(Expected<Order, OrderDto>(order, expression), Write<Order, OrderDto>(order, expression));
        AssertSubsetOf(Expected<Order, OrderDto>(order, expression, WebOptions), Write<Order, OrderDto>(order, expression, WebOptions));
    }

    [Fact]
    public void Only_selected_fields_are_written_in_selection_order()
    {
        var json = Write<Order, OrderDto>(CreateOrder(), "Total,Id,Customer[Email]");
        Assert.Equal(["Total", "Id", "Customer"], Keys(json));
        Assert.Equal(["Email"], JsonNode.Parse(json)!["Customer"]!.AsObject().Select(property => property.Key));
    }

    [Fact]
    public void Names_come_from_the_dto_contract()
    {
        var json = Write<Order, OrderDto>(CreateOrder(), "Id,loyalty_points,Customer[Name]", WebOptions);
        Assert.Equal(["id", "loyalty_points", "customer"], Keys(json));
    }

    [Fact]
    public void Ignored_dto_properties_are_not_written()
    {
        var order = CreateOrder();
        Assert.Equal(["Id"], Keys(Write<Order, OrderDto>(order, "Id,Secret,Note")));
        order.Note = "n";
        Assert.Equal(["Id", "Note"], Keys(Write<Order, OrderDto>(order, "Id,Secret,Note")));
    }

    [Fact]
    public void Global_ignore_condition_is_respected()
    {
        var options = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };
        var order = new Order { Id = 0, Code = "c" };
        Assert.Equal(["Code"], Keys(Write<Order, OrderDto>(order, "Id,Code,Discount", options)));
    }

    [Fact]
    public void Never_ignore_overrides_the_global_condition()
    {
        var options = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        var json = Write<Order, AlwaysWrittenDto>(new Order(), "Code,Note", options);
        Assert.Equal("""{"Code":null}""", json);
        AssertSubsetOf(Expected<Order, AlwaysWrittenDto>(new Order(), "Code,Note", options), json);
    }

    [Fact]
    public void Converters_from_options_and_properties_are_used()
    {
        var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter(), new DayOnlyConverter() } };
        var order = CreateOrder();
        var json = Write<Order, OrderDto>(order, "Status,PlacedAt,Total", options);
        Assert.Equal("""{"Status":"Paid","PlacedAt":"2026-01-02","Total":"12.50 VND"}""", json);
        AssertSubsetOf(Expected<Order, OrderDto>(order, "Status,PlacedAt,Total", options), json);
    }

    [Fact]
    public void Selector_converters_feed_the_written_value()
    {
        var selector = new FieldSelector(new FieldSelectorOptions().AddConverter<int, string>(points => $"{points} pts"));
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
            selector.WriteJson<Order, PointsAsTextDto>(writer, CreateOrder(), "Points");
        Assert.Equal("""{"Points":"3 pts"}""", Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    [Fact]
    public void Fields_that_cannot_be_mapped_are_left_out()
    {
        Assert.Equal("""{"Id":7}""", Write<Order, PointsAsTextDto>(CreateOrder(), "Id,Points"));
    }

    [Fact]
    public void Dto_with_its_own_converter_falls_back_to_projection()
    {
        var order = CreateOrder();
        var json = Write<Order, ConvertedOrderDto>(order, "Id,Code");
        Assert.Equal(JsonSerializer.Serialize(_selector.Select<Order, ConvertedOrderDto>(order, "Id,Code")), json);
        Assert.Equal("\"7:A\\u003C1\\u003E\"", json);
    }

    [Fact]
    public void Arrays_are_written_with_null_items()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
            _selector.WriteJsonArray<Order?, OrderDto>(writer, [CreateOrder(), null, new Order { Id = 2 }], "Id,Customer[Name]");
        Assert.Equal("""[{"Id":7,"Customer":{"Name":"an"}},null,{"Id":2,"Customer":null}]""", Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    [Fact]
    public void Cycles_and_depth_are_guarded()
    {
        var node = new Node();
        node.Children = [node];
        Assert.Throws<InvalidOperationException>(() => Write<Node, NodeDto>(node, "Children"));
    }

    [Fact]
    public void Malformed_expression_throws_before_writing()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer);
        Assert.Throws<FormatException>(() => _selector.WriteJson<Order, OrderDto>(writer, CreateOrder(), "Id["));
        writer.Flush();
        Assert.Equal(0, buffer.WrittenCount);
    }

    public enum OrderStatus { New, Paid }
    public class Customer { public string? Name { get; set; } public string? Email { get; set; } }
    public class CustomerDto { public string? Name { get; set; } public string? Email { get; set; } }
    public class Line { public string? Sku { get; set; } public int Quantity { get; set; } public List<Line?>? Children { get; set; } }
    public class SpecialLine : Line { public string? Note { get; set; } }
    public class LineDto { public string? Sku { get; set; } public int Quantity { get; set; } public string? Note { get; set; } public List<LineDto?>? Children { get; set; } }
    public class Node { public List<Node>? Children { get; set; } }
    public class NodeDto { public List<NodeDto>? Children { get; set; } }

    public class Order
    {
        public int Id { get; set; }
        public string? Code { get; set; }
        public decimal Total { get; set; }
        public double Ratio { get; set; }
        public bool Paid { get; set; }
        public int? Discount { get; set; }
        public int Points { get; set; }
        public Guid Key { get; set; }
        public DateTime PlacedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public OrderStatus Status { get; set; }
        public string? Note { get; set; }
        public string? Secret { get; set; }
        public List<string>? Tags { get; set; }
        public Customer? Customer { get; set; }
        public List<Line?>? Lines { get; set; }
    }

    public class OrderDto
    {
        public int Id { get; set; }
        public string? Code { get; set; }
        [JsonConverter(typeof(MoneyConverter))] public decimal Total { get; set; }
        public double Ratio { get; set; }
        public bool Paid { get; set; }
        public int? Discount { get; set; }
        [JsonPropertyName("loyalty_points")] public int Points { get; set; }
        public Guid Key { get; set; }
        public DateTime PlacedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public OrderStatus Status { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Note { get; set; }
        [JsonIgnore] public string? Secret { get; set; }
        public List<string>? Tags { get; set; }
        public CustomerDto? Customer { get; set; }
        public List<LineDto?>? Lines { get; set; }
    }

    public class AlwaysWrittenDto
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string? Code { get; set; }
        public string? Note { get; set; }
    }

    public class PointsAsTextDto { public int Id { get; set; } public string? Points { get; set; } }

    [JsonConverter(typeof(ConvertedOrderDtoConverter))]
    public class ConvertedOrderDto { public int Id { get; set; } public string? Code { get; set; } }

    public sealed class ConvertedOrderDtoConverter : JsonConverter<ConvertedOrderDto>
    {
        public override ConvertedOrderDto Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, ConvertedOrderDto value, JsonSerializerOptions options)
            => writer.WriteStringValue($"{value.Id}:{value.Code}");
    }

    public sealed class MoneyConverter : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options)
            => writer.WriteStringValue($"{value:0.00} VND");
    }

    public sealed class DayOnlyConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.ToString("yyyy-MM-dd"));
    }
}
