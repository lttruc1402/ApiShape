namespace ApiShape.Tests;

public class ProjectionTests
{
    private readonly FieldSelector _selector = new();

    [Fact]
    public void Same_typed_values_of_every_kind_are_copied()
    {
        var source = new Order { Id = 7, Total = 12.5m, Code = "A1", PlacedAt = new DateTime(2026, 1, 2), Discount = 3, Status = OrderStatus.Paid };
        var result = _selector.Select<Order, OrderDto>(source, "Id,Total,Code,PlacedAt,Discount,Status");
        Assert.Equal(7, result.Id);
        Assert.Equal(12.5m, result.Total);
        Assert.Equal("A1", result.Code);
        Assert.Equal(new DateTime(2026, 1, 2), result.PlacedAt);
        Assert.Equal(3, result.Discount);
        Assert.Equal(OrderStatus.Paid, result.Status);
    }

    [Fact]
    public void Assignable_values_are_copied()
    {
        var customer = new VipCustomer { Name = "an" };
        var source = new Order { Id = 4, Customer = customer, Code = "x" };
        var result = _selector.Select<Order, WidenedOrderDto>(source, "Id,Customer,Code");
        Assert.Equal(4, result.Id);
        Assert.Same(customer, result.Customer);
        Assert.Equal("x", result.Code);
    }

    [Fact]
    public void Struct_sources_are_read()
    {
        var result = _selector.Select<OrderLine, OrderLineDto>(new OrderLine { Sku = "s", Quantity = 2 }, "Sku,Quantity");
        Assert.Equal("s", result.Sku);
        Assert.Equal(2, result.Quantity);
    }

    [Fact]
    public void Same_typed_collections_are_assigned_by_default()
    {
        var source = new Order { Tags = ["a", "b"] };
        var result = _selector.Select<Order, OrderDto>(source, "Tags");
        Assert.Same(source.Tags, result.Tags);
    }

    [Fact]
    public void Same_typed_collections_are_copied_when_enabled()
    {
        var selector = new FieldSelector(new FieldSelectorOptions { CopyCollections = true });
        var source = new Order { Tags = ["a", "b"] };
        var result = selector.Select<Order, OrderDto>(source, "Tags");
        Assert.NotSame(source.Tags, result.Tags);
        Assert.Equal(source.Tags, result.Tags);
    }

    [Fact]
    public void Collections_of_another_type_are_still_converted()
    {
        var source = new Order { Tags = ["a", "b"] };
        var result = _selector.Select<Order, TagArrayDto>(source, "Tags");
        Assert.Equal(["a", "b"], result.Tags!);
    }

    [Fact]
    public void Nested_objects_and_collection_elements_are_created()
    {
        var source = new Order
        {
            Customer = new Customer { Name = "an" },
            Lines = [new Line { Sku = "a", Quantity = 1 }, new Line { Sku = "b", Quantity = 2 }],
        };
        var result = _selector.Select<Order, OrderDto>(source, "Customer[Name],Lines[Sku]");
        Assert.Equal("an", result.Customer!.Name);
        Assert.Equal(["a", "b"], result.Lines!.Select(line => line.Sku));
        Assert.All(result.Lines!, line => Assert.Equal(0, line.Quantity));

        var all = _selector.Select<Order, OrderDto>(source, "Lines");
        Assert.Equal([1, 2], all.Lines!.Select(line => line.Quantity));
    }

    [Fact]
    public void Batch_output_matches_single_output()
    {
        Order[] orders = [new() { Id = 1, Code = "a", Total = 1 }, new() { Id = 2, Code = "b", Total = 2 }];
        var batch = _selector.SelectBatch<Order, OrderDto>(orders, "Id,Total");
        Assert.Equal([1, 2], batch.Select(order => order.Id));
        Assert.Equal([1m, 2m], batch.Select(order => order.Total));
        Assert.All(batch, order => Assert.Null(order.Code));
    }

    public enum OrderStatus { New, Paid }
    public class Customer { public string? Name { get; set; } }
    public class VipCustomer : Customer { }
    public class CustomerDto { public string? Name { get; set; } }
    public class Line { public string? Sku { get; set; } public int Quantity { get; set; } }
    public class LineDto { public string? Sku { get; set; } public int Quantity { get; set; } }
    public struct OrderLine { public string? Sku { get; set; } public int Quantity { get; set; } }
    public class OrderLineDto { public string? Sku { get; set; } public int Quantity { get; set; } }

    public class Order
    {
        public int Id { get; set; }
        public decimal Total { get; set; }
        public string? Code { get; set; }
        public DateTime PlacedAt { get; set; }
        public int Discount { get; set; }
        public OrderStatus Status { get; set; }
        public Customer? Customer { get; set; }
        public List<string>? Tags { get; set; }
        public List<Line>? Lines { get; set; }
    }

    public class OrderDto
    {
        public int Id { get; set; }
        public decimal Total { get; set; }
        public string? Code { get; set; }
        public DateTime PlacedAt { get; set; }
        public int? Discount { get; set; }
        public OrderStatus Status { get; set; }
        public CustomerDto? Customer { get; set; }
        public List<string>? Tags { get; set; }
        public List<LineDto>? Lines { get; set; }
    }

    public class WidenedOrderDto { public int? Id { get; set; } public Customer? Customer { get; set; } public object? Code { get; set; } }
    public class TagArrayDto { public string[]? Tags { get; set; } }
}
