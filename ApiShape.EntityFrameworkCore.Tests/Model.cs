using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ApiShape.EntityFrameworkCore.Tests;

public enum Status { New, Paid }

public class Order
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public Status Status { get; set; }
    public int? Priority { get; set; }
    public int Quantity { get; set; }
    public string? InternalNote { get; set; }
    public Customer? Customer { get; set; }
    public Address ShipTo { get; set; } = new();
    public Period Period { get; set; } = new();
#if NET10_0_OR_GREATER // optional complex types came with EF Core 10
    public Period? Warranty { get; set; }
#endif
    public List<Line> Lines { get; set; } = [];
    public ICollection<Tag> Tags { get; set; } = [];
    public List<string> Labels { get; set; } = [];
    [NotMapped] public string Title => $"{Code}/{Status}";
}

public class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public Customer? Referrer { get; set; }
}

/// <summary>Mapped as an owned type.</summary>
public class Address { public string? City { get; set; } public string? Street { get; set; } }

/// <summary>Mapped as a complex type.</summary>
public class Period { public int From { get; set; } public int To { get; set; } public Grace Grace { get; set; } = new(); }

/// <summary>A complex type inside another.</summary>
public class Grace { public int Days { get; set; } public string Reason { get; set; } = ""; }

public class Line { public int Id { get; set; } public string Sku { get; set; } = ""; public int Count { get; set; } public Product? Product { get; set; } }
public class Product { public int Id { get; set; } public string Name { get; set; } = ""; public Status State { get; set; } }
public class Tag { public int Id { get; set; } public string Name { get; set; } = ""; }

public class OrderDto
{
    public int Id { get; set; }
    [JsonPropertyName("no")] public string? Code { get; init; }
    public string? Status { get; set; }
    public int Priority { get; set; }
    public int? Quantity { get; set; }
    public CustomerDto? Customer { get; set; }
    public AddressDto? ShipTo { get; set; }
    public PeriodDto? Period { get; set; }
#if NET10_0_OR_GREATER
    public PeriodDto? Warranty { get; set; }
#endif
    public IReadOnlyList<LineDto>? Lines { get; set; }
    public HashSet<TagDto>? Tags { get; set; }
    public string[]? Labels { get; set; }
    public string? Title { get; set; }
}

public class CustomerDto { public string? Name { get; set; } public string? Email { get; set; } }
public class AddressDto { public string? City { get; set; } public string? Street { get; set; } }
public class PeriodDto { public int From { get; set; } public int To { get; set; } public GraceDto? Grace { get; set; } }
public class GraceDto { public int Days { get; set; } public string? Reason { get; set; } }
public class LineDto { public string? Sku { get; set; } public int Count { get; set; } public ProductDto? Product { get; set; } }
public class ProductDto { public string? Name { get; set; } public string? State { get; set; } }
public class TagDto { public string? Name { get; set; } }

/// <summary>Keeps entities and collections in other containers.</summary>
public class EntityShapedDto { public Customer? Customer { get; set; } public Line[]? Lines { get; set; } public List<Tag>? Tags { get; set; } }

public class PersonDto { public string? Name { get; set; } public PersonDto? Referrer { get; set; } }

public class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<Customer> Customers => Set<Customer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Order>(order =>
        {
            order.OwnsOne(o => o.ShipTo);
            order.ComplexProperty(o => o.Period, period => period.ComplexProperty(p => p.Grace));
#if NET10_0_OR_GREATER
            order.ComplexProperty(o => o.Warranty, period => period.ComplexProperty(p => p!.Grace));
#endif
        });
}

/// <summary>An in-memory SQLite database with two orders: a full one, and one with everything optional missing.</summary>
public sealed class ShopDatabase : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public ShopDatabase()
    {
        _connection.Open();
        using var context = CreateContext();
        context.Database.EnsureCreated();
        var full = new Order
        {
            Id = 1, Code = "A-1", Status = Status.Paid, Priority = 5, Quantity = 2, InternalNote = "secret",
            Customer = new Customer { Name = "An", Email = "an@example.test", PasswordHash = "hash", Referrer = new Customer { Name = "Binh" } },
            ShipTo = new Address { City = "Hue", Street = "Le Loi" }, Period = new Period { From = 1, To = 9, Grace = new Grace { Days = 2, Reason = "rain" } },
            Lines = { new Line { Sku = "tea", Count = 3, Product = new Product { Name = "Tea", State = Status.Paid } }, new Line { Sku = "cup", Count = 1 } },
            Tags = { new Tag { Name = "gift" }, new Tag { Name = "rush" } }, Labels = ["x", "y"],
        };
#if NET10_0_OR_GREATER
        full.Warranty = new Period { From = 3, To = 4 };
#endif
        context.Add(full);
        context.Add(new Order { Id = 2, Code = "A-2", ShipTo = new Address { City = "Vinh" } });
        context.SaveChanges();
    }

    public ShopContext CreateContext() => new(new DbContextOptionsBuilder<ShopContext>().UseSqlite(_connection).Options);

    public void Dispose() => _connection.Dispose();
}
