using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace ApiShape.EntityFrameworkCore.Tests;

public class SelectFieldsTests(ShopDatabase database) : IClassFixture<ShopDatabase>
{
    private static readonly FieldSelector Selector = new(new FieldSelectorOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase.ConvertName }
        .AddConverter<Status, string>(status => status.ToString().ToLowerInvariant()));

    /// <summary>The query gives what loading the whole graph and projecting it in memory gives.</summary>
    [Theory]
    [InlineData("id")]
    [InlineData("no,id")]
    [InlineData("id,id,no")]
    [InlineData("status")]
    [InlineData("priority,quantity")]
    [InlineData("customer")]
    [InlineData("customer[name]")]
    [InlineData("customer[name],customer[email]")]
    [InlineData("shipTo,period")]
    [InlineData("shipTo[city],period[to]")]
    [InlineData("lines")]
    [InlineData("lines[sku]")]
    [InlineData("lines[sku,product[name,state]]")]
    [InlineData("tags")]
    [InlineData("tags[name],lines[count]")]
    [InlineData("labels")]
    [InlineData("title")]
    [InlineData("period[grace[days],to]")]
    [InlineData("unknown")]
#if NET10_0_OR_GREATER
    [InlineData("warranty[to],period[to]")]
#endif
    [InlineData("|i")]
    [InlineData("customer[email],lines|i")]
    public async Task Matches_the_in_memory_projection(string fields)
    {
        await using var context = database.CreateContext();
        var orders = await context.Orders.Include(order => order.Customer).Include(order => order.Tags)
            .Include(order => order.Lines).ThenInclude(line => line.Product).AsNoTracking().OrderBy(order => order.Id).ToListAsync();
        var expected = Selector.SelectBatch<Order, OrderDto>(orders, fields);

        var actual = await context.Orders.OrderBy(order => order.Id).SelectFields<Order, OrderDto>(Selector, fields).ToListAsync();

        Assert.Equal(2, actual.Count);
        Assert.Equal(Serialize(expected), Serialize(actual));

        // SQL returns the items of a collection in any order.
        static string Serialize(List<OrderDto> orders)
        {
            foreach (var order in orders)
            {
                order.Lines = order.Lines?.OrderBy(line => line.Sku).ThenBy(line => line.Count).ToList();
                order.Tags = order.Tags?.OrderBy(tag => tag.Name).ToHashSet();
            }

            return JsonSerializer.Serialize(orders);
        }
    }

    [Theory]
    [InlineData("period[to]", "Period_To")]
    [InlineData("period[grace[days]]", "Period_Grace_Days")]
    [InlineData("shipTo[city]", "ShipTo_City")]
    public void Reads_only_the_selected_columns_of_owned_and_complex_types(string fields, string column)
    {
        using var context = database.CreateContext();
        var filtered = context.Orders.Where(order => order.Id > 0);
        var sql = filtered.SelectFields<Order, OrderDto>(Selector, fields).ToQueryString();

        Assert.Contains(column, sql);
        Assert.DoesNotContain("InternalNote", sql);
        Assert.DoesNotContain("Period_From", sql);
        Assert.DoesNotContain("Period_Grace_Reason", sql);
        Assert.DoesNotContain("ShipTo_Street", sql);
    }

    [Fact]
    public void Reads_only_the_selected_columns()
    {
        using var context = database.CreateContext();
        var sql = context.Orders.SelectFields<Order, OrderDto>(Selector, "id,status").ToQueryString();

        Assert.Equal("""SELECT "o"."Id", "o"."Status" FROM "Orders" AS "o" """.Trim(), string.Join(' ', sql.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
    }

    [Fact]
    public void Joins_only_the_selected_tables_and_never_reads_entity_only_columns()
    {
        using var context = database.CreateContext();
        var sql = context.Orders.SelectFields<Order, OrderDto>(Selector, "customer[name]").ToQueryString();

        Assert.Contains("\"Name\"", sql);
        Assert.Contains("JOIN \"Customers\"", sql);
        Assert.DoesNotContain("\"Line\"", sql);
        Assert.DoesNotContain("\"Email\"", sql);
        Assert.DoesNotContain("PasswordHash", context.Orders.SelectFields<Order, OrderDto>(Selector, "title|i").ToQueryString());
        Assert.DoesNotContain("InternalNote", context.Orders.SelectFields<Order, OrderDto>(Selector, "title|i").ToQueryString());
    }

    [Fact]
    public async Task Composes_with_filters_paging_and_split_queries()
    {
        await using var context = database.CreateContext();
        var page = await context.Orders.Where(order => order.Code.StartsWith("A")).OrderByDescending(order => order.Id).Skip(1).Take(1)
            .AsSplitQuery().SelectFields<Order, OrderDto>(Selector, "id,lines[sku],tags[name]").ToListAsync();

        var order = Assert.Single(page);
        Assert.Equal(1, order.Id);
        Assert.Equal(["cup", "tea"], order.Lines!.Select(line => line.Sku).Order());
        Assert.Equal(2, order.Tags!.Count);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Entities_can_be_targets_and_property_types()
    {
        await using var context = database.CreateContext();
        var customer = await context.Customers.OrderBy(c => c.Id).Where(c => c.Name == "An").SelectFields<Customer, Customer>(Selector, "name,referrer[name]").SingleAsync();
        Assert.Equal(("An", "", "Binh"), (customer.Name, customer.PasswordHash, customer.Referrer!.Name));

        var shaped = await context.Orders.Where(order => order.Id == 1).SelectFields<Order, EntityShapedDto>(Selector, "|i").SingleAsync();
        Assert.Equal("An", shaped.Customer!.Name);
        Assert.Equal(2, shaped.Lines!.Length);
        Assert.Equal(2, shaped.Tags!.Count);
    }

    [Fact]
    public async Task Recursive_dtos_need_their_fields_listed()
    {
        await using var context = database.CreateContext();
        Assert.Throws<NotSupportedException>(() => context.Customers.SelectFields<Customer, PersonDto>(Selector, "|i"));

        var person = await context.Customers.Where(c => c.Name == "An").SelectFields<Customer, PersonDto>(Selector, "name,referrer[name]").SingleAsync();
        Assert.Equal("Binh", person.Referrer!.Name);
        person = await context.Customers.Where(c => c.Name == "An").SelectFields<Customer, PersonDto>(Selector, "referrer|i").SingleAsync();
        Assert.Equal(("An", null), (person.Name, person.Referrer));
    }

    [Fact]
    public void Malformed_expressions_fail_before_the_query_runs()
    {
        using var context = database.CreateContext();
        Assert.Throws<FormatException>(() => context.Orders.SelectFields<Order, OrderDto>(Selector, "customer[name"));
    }

    [Fact]
    public async Task Repeated_selections_reuse_the_compiled_query_and_their_own_converters()
    {
        var other = new FieldSelector(new FieldSelectorOptions().AddConverter<Status, string>(status => $"other:{status}"));
        await using var context = database.CreateContext();
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal("paid", (await context.Orders.SelectFields<Order, OrderDto>(Selector, "id,status").FirstAsync(order => order.Id == 1)).Status);
            Assert.Equal("other:Paid", (await context.Orders.SelectFields<Order, OrderDto>(other, "Id,Status").FirstAsync(order => order.Id == 1)).Status);
        }
    }
}
