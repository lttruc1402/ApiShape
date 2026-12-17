using ApiShape.AspNetCore;
using ApiShape.Example.Models;
using Microsoft.Extensions.Caching.Memory;

var builder = WebApplication.CreateBuilder(args);

// Registers ApiShaper, the app's field selector (inject it to shape values yourself, as in 4 and 5 below).
// Field names are camelCase, like the JSON clients receive.
// DefaultFieldExpression = "|i": a request without ?fields= still gets the DTO shape (every DTO field), so entity-only
// fields such as InternalNote or PasswordHash never reach the client. Leave it null to fall back to the normal formatters.
builder.Services.AddApiShape(
    selector => selector.AddConverter<OrderStatus, string>(status => status.ToString().ToLowerInvariant()),
    web => web.DefaultFieldExpression = "|i");
builder.Services.AddControllers(options => options.AddApiShapeFilter());
builder.Services.AddProblemDetails();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<OrderStore>();

var app = builder.Build();

// 1. Minimal API, explicit result: the fields come from ?fields=, every field when there is none.
//    GET /orders?fields=id,status,customer[name]
//    GET /orders?fields=lines|i          (every field except lines)
app.MapGet("/orders", (OrderStore store) => ApiShapeResults.Select<OrderDto>(store.All()));

// 2. Minimal API, filter: the handler returns entities; requests with ?fields= are shaped, others are not.
//    GET /filtered/orders/7?fields=code,total
var filtered = app.MapGroup("/filtered").WithApiShape<OrderDto>();
filtered.MapGet("/orders/{id:int}", (int id, OrderStore store) =>
    store.Find(id) is { } order ? Results.Ok(order) : Results.NotFound());

// 3. Streaming: an IAsyncEnumerable is written item by item and flushed as it goes.
//    GET /orders/stream?fields=id,code
app.MapGet("/orders/stream", (OrderStore store) => ApiShapeResults.Select<OrderDto>(store.StreamAsync()));

// 4. Caching the shaped JSON: write it once as UTF-8 bytes, then serve the bytes. Output is deterministic
//    (fields follow the DTO's declaration order or the order the client asked for), so the bytes can be shared.
//    GET /cached/orders/7?fields=id,customer[name]
app.MapGet("/cached/orders/{id:int}", (int id, string? fields, OrderStore store, ApiShaper shaper, IMemoryCache cache) =>
{
    var expression = string.IsNullOrWhiteSpace(fields) ? "|i" : fields;
    try
    {
        shaper.ValidateFieldExpression(expression);
    }
    catch (FormatException exception)
    {
        return Results.Problem(exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }

    var bytes = cache.GetOrCreate((id, expression), entry =>
    {
        entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
        // Written with the app's JSON options, the same bytes SelectedJsonResult would send.
        return store.Find(id) is { } order ? shaper.ToJsonBytes<Order, OrderDto>(order, expression) : null;
    });

    return bytes is null ? Results.NotFound() : Results.Bytes(bytes, "application/json");
});

// 5. Without HTTP: DTOs with only the selected properties set (the others keep their defaults), or a dictionary of
//    just the selected values.
//    GET /examples
app.MapGet("/examples", (OrderStore store, ApiShaper shaper) =>
{
    var order = store.Find(4)!;
    var dto = shaper.Select<Order, OrderDto>(order, "id,code,customer[name]");
    var page = shaper.SelectBatch<Order, OrderDto>(store.All().Take(3).ToList(), "id,total");
    var values = shaper.Select(order, "id,status,lines[sku]");
    return Results.Ok(new { dto, page, values });
});

app.MapControllers();
app.Run();

public partial class Program;
