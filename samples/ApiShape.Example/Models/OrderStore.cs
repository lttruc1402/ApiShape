namespace ApiShape.Example.Models;

/// <summary>An in-memory stand-in for a database.</summary>
public sealed class OrderStore
{
    private readonly List<Order> _orders = Enumerable.Range(1, 20).Select(Create).ToList();

    public IReadOnlyList<Order> All() => _orders;

    public Order? Find(int id) => _orders.FirstOrDefault(order => order.Id == id);

    public async IAsyncEnumerable<Order> StreamAsync()
    {
        foreach (var order in _orders)
        {
            await Task.Yield();
            yield return order;
        }
    }

    private static Order Create(int id) => new()
    {
        Id = id,
        Code = $"SO-{id:D4}",
        Status = (OrderStatus)(id % 3),
        CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(id),
        Total = id * 15m,
        InternalNote = "do not expose",
        Customer = id % 5 == 0 ? null : new Customer
        {
            Id = 100 + id % 4,
            Name = $"Customer {id % 4}",
            Email = id % 2 == 0 ? $"customer{id % 4}@example.com" : "",
            PasswordHash = "hash",
        },
        Lines =
        [
            new() { Sku = "A-1", ProductName = "Coffee", Quantity = id % 3 + 1, UnitPrice = 5m },
            new() { Sku = "B-2", ProductName = "Tea", Quantity = 1, UnitPrice = id * 15m - (id % 3 + 1) * 5m },
        ],
    };
}
