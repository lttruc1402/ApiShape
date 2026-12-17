# ApiShape

Field selection for .NET. Give it an expression such as `id,customer[name],lines[sku]` and it shapes an object (or a
list of them) into exactly those fields: as DTOs, as a dictionary, or as JSON written straight to a `Utf8JsonWriter`
without creating the DTOs at all.

- **One expression syntax** for flat fields, nested objects and collections, and "everything except".
- **Follows your DTO's `System.Text.Json` contract**: `[JsonPropertyName]`, `[JsonIgnore]`, converters, naming policies.
- **Fast on repeated calls**: parsed expressions and mapping plans are cached, and hot plans are compiled.
- **Deterministic output**: fields follow the order you list them, or the DTO's declaration order, so the same data
  always produces the same bytes (safe to cache and share between instances).
- **ASP.NET Core integration**: `?fields=` partial responses for minimal APIs and MVC, streamed to the response body.

| Package | |
|---|---|
| `ApiShape.Core` | `FieldSelector`: DTO, dictionary and JSON output. |
| `ApiShape.AspNetCore` | `?fields=` for minimal APIs and MVC. |

```
dotnet add package ApiShape.AspNetCore   # ASP.NET Core apps (includes ApiShape.Core)
dotnet add package ApiShape.Core         # anything else
```

| Package | Targets |
|---|---|
| `ApiShape.Core` | .NET 8, 9, 10, 11 and .NET Standard 2.0 (.NET Framework 4.6.2+, Mono, Unity) |
| `ApiShape.AspNetCore` | .NET 8, 9, 10, 11 |

On .NET Standard the hot paths are still compiled where the runtime can compile expressions; on ahead-of-time
platforms (such as IL2CPP) the reflection paths are used.

## Expressions

| Expression | Selects |
|---|---|
| `id,code` | `id` and `code` |
| `id,customer[name,email]` | `id`, and `name` and `email` of `customer` |
| `lines[sku,quantity]` | `sku` and `quantity` of every item in `lines` |
| `customer` | `customer` with all of its fields |
| `lines,customer\|i` | every field except `lines` and `customer` |
| `customer[email]\|i` | every field, and every `customer` field except `email` |

The separators can be changed in `FieldSelectorOptions`.

## ASP.NET Core

```csharp
builder.Services.AddApiShape(
    selector => selector.AddConverter<OrderStatus, string>(status => status.ToString()),
    web => web.DefaultFieldExpression = "|i");   // no ?fields= => every DTO field

builder.Services.AddControllers(options => options.AddApiShapeFilter());

// Explicit result: GET /orders?fields=id,customer[name]
app.MapGet("/orders", (OrderStore store) => ApiShapeResults.Select<OrderDto>(store.All()));

// Filter: the handler returns entities, the response is shaped as OrderDto.
app.MapGroup("/api").WithApiShape<OrderDto>()
   .MapGet("/orders/{id:int}", (int id, OrderStore store) => store.Find(id));
```

```csharp
[ApiController, Route("orders"), ApiShape(typeof(OrderDto))]
public class OrdersController(OrderStore store) : ControllerBase
{
    [HttpGet] public IReadOnlyList<Order> GetAll() => store.All();
}
```

- Field names are camelCase by default, the same as the JSON clients receive.
- Collections and `IAsyncEnumerable<T>` are written item by item and flushed as they go.
- A malformed expression returns `400` problem details.
- `[SkipApiShape]` opts an action out.

Only properties of the DTO can be selected, so entity-only data (password hashes, internal notes) never reaches the
client. Set `DefaultFieldExpression` (or `DefaultFields` on the attribute / filter) so that requests without `?fields=`
are shaped too; when it is null they fall back to the normal formatters.

### Shaping values yourself: `ApiShaper`

`AddApiShape` registers a singleton `ApiShaper`, the app's field selector. Inject it to shape values outside a response,
for example to cache the JSON. It writes with the app's JSON options (`ConfigureHttpJsonOptions`), so the bytes are the
same as the response would be.

```csharp
app.MapGet("/cached/orders/{id:int}", (int id, string fields, OrderStore store, ApiShaper shaper, IMemoryCache cache) =>
{
    var bytes = cache.GetOrCreate((id, fields), _ => shaper.ToJsonBytes<Order, OrderDto>(store.Find(id)!, fields));
    return Results.Bytes(bytes!, "application/json");
});
```

`ApiShaper` has its own `FieldSelector` (`shaper.Selector`); no `FieldSelector` is registered, so one the app registers
for other purposes neither affects responses nor is affected by `AddApiShape`.

## Without ASP.NET Core

```csharp
var selector = new FieldSelector();   // create once, reuse: it is thread-safe and holds the caches

OrderDto dto = selector.Select<Order, OrderDto>(order, "id,customer[name]");
List<OrderDto> page = selector.SelectBatch<Order, OrderDto>(orders, "id,total");
Dictionary<string, object?> values = selector.Select(order, "id,lines[sku]");

// JSON straight from the entity, no DTO objects created:
var buffer = new ArrayBufferWriter<byte>();
using (var writer = new Utf8JsonWriter(buffer))
    selector.WriteJson<Order, OrderDto>(writer, order, "id,customer[name]", JsonSerializerOptions.Web);
byte[] json = buffer.WrittenSpan.ToArray();   // e.g. store in a cache
```

## Upgrading from 1.x

`AddApiShape` registers `ApiShaper` instead of `FieldSelector`. Inject `ApiShaper` where you injected `FieldSelector`;
it has the same `Select`, `SelectBatch`, `WriteJson`, `WriteJsonArray` and `ValidateFieldExpression` methods, and
`Selector` for the rest. `WriteJson` without options now uses the app's JSON options.

## Example

[`samples/ApiShape.Example`](samples/ApiShape.Example) is a runnable web API covering minimal APIs, MVC, streaming,
caching the shaped JSON and use without HTTP. Run it and try the requests in
[`ApiShape.Example.http`](samples/ApiShape.Example/ApiShape.Example.http):

```
dotnet run --project samples/ApiShape.Example
```

## Building

```
dotnet test
dotnet pack -c Release -o artifacts
```

## License

[MIT](LICENSE)
