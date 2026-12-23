using Microsoft.EntityFrameworkCore;

namespace ApiShape.Example.Models;

/// <summary>The orders of <see cref="OrderStore"/> in an SQLite database.</summary>
public sealed class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Customer>().Property(customer => customer.Id).ValueGeneratedNever();
        modelBuilder.Entity<OrderLine>().Property<int>("Id");
        modelBuilder.Entity<OrderLine>().HasKey("Id");
    }

    public void Seed(OrderStore store)
    {
        Database.EnsureCreated();
        var customers = store.All().Select(order => order.Customer).OfType<Customer>().DistinctBy(customer => customer.Id).ToDictionary(customer => customer.Id);
        foreach (var order in store.All())
        {
            Orders.Add(new Order
            {
                Id = order.Id, Code = order.Code, Status = order.Status, CreatedAt = order.CreatedAt, Total = order.Total,
                InternalNote = order.InternalNote, Customer = order.Customer is { } customer ? customers[customer.Id] : null, Lines = order.Lines,
            });
        }

        SaveChanges();
    }
}
