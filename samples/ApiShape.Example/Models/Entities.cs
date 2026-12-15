namespace ApiShape.Example.Models;

// What the data layer returns. Secret fields never reach the client, because the DTOs below have no such properties.

public sealed class Order
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public OrderStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public decimal Total { get; set; }
    public string InternalNote { get; set; } = "";
    public Customer? Customer { get; set; }
    public List<OrderLine> Lines { get; set; } = [];
}

public sealed class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
}

public sealed class OrderLine
{
    public string Sku { get; set; } = "";
    public string ProductName { get; set; } = "";
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}

public enum OrderStatus
{
    Pending,
    Paid,
    Shipped,
}
