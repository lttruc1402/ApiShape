using System.Text.Json;
using System.Text.Json.Serialization;

namespace ApiShape.Tests;

/// <summary>Pins the behavior of nested selections, collections and dictionary output.</summary>
public class NestedSelectionTests
{
    private readonly FieldSelector _selector = new();

    private static Order CreateOrder() => new()
    {
        Id = 1,
        Code = "A",
        Customer = new Customer { Name = "an", Email = "an@x" },
        Lines =
        [
            new Line { Sku = "a", Quantity = 1, Children = [new Line { Sku = "a.1", Quantity = 5 }] },
            null,
            new SpecialLine { Sku = "b", Quantity = 2, Note = "gift" },
        ],
    };

    [Fact]
    public void Nested_object_and_collection_fields_are_selected()
    {
        var result = _selector.Select<Order, OrderDto>(CreateOrder(), "Id,Customer[Name],Lines[Sku,Note]");

        Assert.Equal(1, result.Id);
        Assert.Null(result.Code);
        Assert.Equal("an", result.Customer!.Name);
        Assert.Null(result.Customer.Email);
        Assert.Equal(3, result.Lines!.Count);
        Assert.Equal("a", result.Lines[0]!.Sku);
        Assert.Equal(0, result.Lines[0]!.Quantity);
        Assert.Null(result.Lines[0]!.Children);
        Assert.Null(result.Lines[1]);
        Assert.Equal("gift", result.Lines[2]!.Note);
    }

    [Fact]
    public void Nested_collections_inside_collections_are_selected()
    {
        var result = _selector.Select<Order, OrderDto>(CreateOrder(), "Lines[Sku,Children[Quantity]]");
        var child = Assert.Single(result.Lines![0]!.Children!);
        Assert.Null(child!.Sku);
        Assert.Equal(5, child.Quantity);
        Assert.Null(result.Lines[2]!.Children);
    }

    [Fact]
    public void Exclusion_applies_at_every_level()
    {
        var result = _selector.Select<Order, OrderDto>(CreateOrder(), "Code,Customer[Name],Lines[Quantity]|i");

        Assert.Equal(1, result.Id);
        Assert.Null(result.Code);
        Assert.Null(result.Customer!.Name);
        Assert.Equal("an@x", result.Customer.Email);
        Assert.Equal("a", result.Lines![0]!.Sku);
        Assert.Equal(0, result.Lines[0]!.Quantity);
        Assert.Equal("a.1", result.Lines[0]!.Children![0]!.Sku);
        Assert.Equal(5, result.Lines[0]!.Children![0]!.Quantity);
    }

    [Fact]
    public void Collections_selected_whole_are_projected_deeply()
    {
        var result = _selector.Select<Order, OrderDto>(CreateOrder(), "Lines");
        Assert.Equal(1, result.Lines![0]!.Quantity);
        Assert.Equal(5, result.Lines[0]!.Children![0]!.Quantity);
        Assert.Null(result.Lines[1]);
        Assert.Equal("gift", result.Lines[2]!.Note);
    }

    [Fact]
    public void Null_nested_values_stay_null()
    {
        var order = new Order { Id = 2 };
        var result = _selector.Select<Order, OrderDto>(order, "Id,Customer[Name],Lines[Sku]");
        Assert.Equal(2, result.Id);
        Assert.Null(result.Customer);
        Assert.Null(result.Lines);
    }

    [Fact]
    public void Batch_nested_selection_matches_single_selection()
    {
        Order[] orders = [CreateOrder(), new Order { Id = 9, Customer = new Customer { Name = "b" } }];
        var batch = _selector.SelectBatch<Order, OrderDto>(orders, "Id,Customer[Name]");
        Assert.Equal(["an", "b"], batch.Select(order => order.Customer!.Name));
        Assert.Equal([1, 9], batch.Select(order => order.Id));
    }

    [Fact]
    public void Cycles_in_whole_collection_projection_throw()
    {
        var node = new Node();
        node.Children = [node];
        var exception = Assert.Throws<InvalidOperationException>(() => _selector.Select<Node, NodeDto>(node, "Children"));
        Assert.Contains("cycle", exception.Message);
    }

    [Fact]
    public void Nested_object_selected_whole_is_projected_with_all_fields()
    {
        var result = _selector.Select<Order, OrderDto>(CreateOrder(), "Id,Customer");
        Assert.Equal("an", result.Customer!.Name);
        Assert.Equal("an@x", result.Customer.Email);

        var everything = _selector.Select<Order, OrderDto>(CreateOrder(), "|i");
        Assert.Equal("an@x", everything.Customer!.Email);
        Assert.Equal(5, everything.Lines![0]!.Children![0]!.Quantity);
    }

    [Fact]
    public void Nested_object_selected_whole_works_in_batches_and_string_arrays()
    {
        Order[] orders = [CreateOrder(), new Order { Id = 2 }];
        var batch = _selector.SelectBatch<Order, OrderDto>(orders, ["Id", "Customer"]);
        Assert.Equal("an", batch[0].Customer!.Name);
        Assert.Null(batch[1].Customer);
        Assert.Equal("an", _selector.Select<Order, OrderDto>(orders[0], ["Customer"]).Customer!.Name);
    }

    [Fact]
    public void Cycles_in_whole_object_projection_throw()
    {
        var person = new Person { Name = "a" };
        person.Friend = new Person { Name = "b", Friend = person };
        var exception = Assert.Throws<InvalidOperationException>(() => _selector.Select<Person, PersonDto>(person, "Friend"));
        Assert.Contains("cycle", exception.Message);

        var chain = _selector.Select<Person, PersonDto>(new Person { Name = "a", Friend = new Person { Name = "b" } }, "Friend");
        Assert.Equal("b", chain.Friend!.Name);
    }

    [Fact]
    public void Target_json_property_names_and_naming_policy_are_used_for_matching()
    {
        var selector = new FieldSelector(new FieldSelectorOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase.ConvertName });
        var result = selector.Select<Order, RenamedOrderDto>(CreateOrder(), "id,order_code");
        Assert.Equal(1, result.Id);
        Assert.Equal("A", result.Code);
    }

    [Fact]
    public void Dictionary_output_contains_nested_dictionaries_and_lists()
    {
        var result = _selector.Select(CreateOrder(), "Id,Customer[Name],Lines[Sku]");

        Assert.Equal(["Id", "Customer", "Lines"], result.Keys);
        var customer = Assert.IsType<Dictionary<string, object?>>(result["Customer"]);
        Assert.Equal(["Name"], customer.Keys);
        var lines = Assert.IsType<List<Dictionary<string, object?>?>>(result["Lines"]);
        Assert.Equal("a", lines[0]!["Sku"]);
        Assert.Null(lines[1]);
        Assert.Equal(["Sku"], lines[2]!.Keys);
    }

    [Fact]
    public void Dictionary_output_supports_exclusion_and_leaf_values()
    {
        var order = CreateOrder();
        var result = _selector.Select(order, "Code,Customer[Email]|i");

        Assert.DoesNotContain("Code", result.Keys);
        Assert.Equal(1, result["Id"]);
        Assert.Same(order.Lines, result["Lines"]);
        var customer = Assert.IsType<Dictionary<string, object?>>(result["Customer"]);
        Assert.Equal(["Name"], customer.Keys);
    }

    [Fact]
    public void Dictionary_output_uses_source_names_and_policy()
    {
        var selector = new FieldSelector(new FieldSelectorOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase.ConvertName });
        var result = selector.Select(new RenamedSource { Id = 3, Code = "c" }, "id,order_code");
        Assert.Equal(["id", "order_code"], result.Keys);
    }

    [Fact]
    public void Flat_selection_preserves_expression_order()
    {
        var result = _selector.Select(CreateOrder(), "Code,Id");
        Assert.Equal(["Code", "Id"], result.Keys);
    }

    private static Node CreateChain(int length)
    {
        var head = new Node();
        var current = head;
        for (var index = 1; index < length; index++)
        {
            var next = new Node();
            current.Children = [next];
            current = next;
        }
        return head;
    }

    private static int ChainLength(NodeDto? node)
    {
        var length = 0;
        while (node is not null)
        {
            length++;
            node = node.Children is [var next] ? next : null;
        }
        return length;
    }

    [Fact]
    public void Graphs_deeper_than_MaxDepth_throw()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => _selector.Select<Node, NodeDto>(CreateChain(100), "Children"));
        Assert.Contains("maximum depth of 64", exception.Message);
    }

    [Fact]
    public void Very_deep_graphs_do_not_use_the_call_stack()
    {
        var selector = new FieldSelector(new FieldSelectorOptions { MaxDepth = 1_000_000 });
        var result = selector.Select<Node, NodeDto>(CreateChain(200_000), "Children");
        Assert.Equal(200_000, ChainLength(result));
    }

    [Fact]
    public void MaxDepth_must_be_positive()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FieldSelector(new FieldSelectorOptions { MaxDepth = 0 }));
    }

    [Fact]
    public void Empty_nested_list_selects_the_field_as_a_whole()
    {
        var order = CreateOrder();
        var result = _selector.Select<Order, OrderDto>(order, "Lines[]");
        Assert.Equal(1, result.Lines![0]!.Quantity);
    }

    public class Customer { public string? Name { get; set; } public string? Email { get; set; } }
    public class CustomerDto { public string? Name { get; set; } public string? Email { get; set; } }
    public class Line { public string? Sku { get; set; } public int Quantity { get; set; } public List<Line?>? Children { get; set; } }
    public class SpecialLine : Line { public string? Note { get; set; } }
    public class LineDto { public string? Sku { get; set; } public int Quantity { get; set; } public string? Note { get; set; } public List<LineDto?>? Children { get; set; } }

    public class Order
    {
        public int Id { get; set; }
        public string? Code { get; set; }
        public Customer? Customer { get; set; }
        public List<Line?>? Lines { get; set; }
    }

    public class OrderDto
    {
        public int Id { get; set; }
        public string? Code { get; set; }
        public CustomerDto? Customer { get; set; }
        public List<LineDto?>? Lines { get; set; }
    }

    public class RenamedOrderDto
    {
        public int Id { get; set; }
        [JsonPropertyName("order_code")] public string? Code { get; set; }
    }

    public class RenamedSource
    {
        public int Id { get; set; }
        [JsonPropertyName("order_code")] public string? Code { get; set; }
    }

    public class Person { public string? Name { get; set; } public Person? Friend { get; set; } }
    public class PersonDto { public string? Name { get; set; } public PersonDto? Friend { get; set; } }
    public class Node { public List<Node>? Children { get; set; } }
    public class NodeDto { public List<NodeDto>? Children { get; set; } }
}
