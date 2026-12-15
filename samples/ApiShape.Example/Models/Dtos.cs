using System.Text.Json.Serialization;

namespace ApiShape.Example.Models;

// The public contract. Field names, [JsonPropertyName], [JsonIgnore] and converters all apply to the selected output.

public sealed class OrderDto
{
    public int Id { get; set; }
    public string? Code { get; set; }

    // Converted from the OrderStatus enum by the converter registered in Program.cs.
    public string? Status { get; set; }

    public DateTime CreatedAt { get; set; }
    public decimal Total { get; set; }
    public CustomerDto? Customer { get; set; }
    public List<OrderLineDto>? Lines { get; set; }
}

public sealed class CustomerDto
{
    public int Id { get; set; }
    public string? Name { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Email { get; set; }
}

public sealed class OrderLineDto
{
    public string? Sku { get; set; }

    [JsonPropertyName("product")]
    public string? ProductName { get; set; }

    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}
