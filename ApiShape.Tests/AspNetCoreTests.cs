using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ApiShape.AspNetCore;

namespace ApiShape.Tests;

public sealed class AspNetCoreTests : IAsyncLifetime
{
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddApiShape(configureWeb: web => web.FlushThresholdBytes = 64);
        builder.Services.AddProblemDetails();
        builder.Services.AddControllers(options => options.AddApiShapeFilter())
            .AddApplicationPart(typeof(AspNetCoreTests).Assembly);

        _app = builder.Build();
        _app.MapGet("/minimal/orders", () => ApiShapeResults.Select<WebOrderDto>(WebData.Orders()));
        _app.MapGet("/minimal/orders/stream", () => ApiShapeResults.Select<WebOrderDto>(WebData.Stream()));
        _app.MapPost("/minimal/orders", () => ApiShapeResults.Select<WebOrderDto>(WebData.Orders()[0], "id,code", StatusCodes.Status201Created));
        _app.MapGet("/minimal/nothing", () => ApiShapeResults.Select<WebOrderDto>(null));
        _app.MapGet("/minimal/dtos", () => ApiShapeResults.Select(new[] { new WebCustomerDto { Name = "an", Email = "an@x" } }));
        _app.MapGet("/filtered/orders", () => WebData.Orders()).WithApiShape<WebOrderDto>();
        _app.MapGet("/filtered/orders/{id:int}", async (int id) =>
        {
            await Task.Yield();
            return TypedResults.Ok(WebData.Orders()[id - 1]);
        }).WithApiShape<WebOrderDto>(defaultFields: "id");
        _app.MapGet("/filtered/missing", () => TypedResults.NotFound(WebData.Orders()[0])).WithApiShape<WebOrderDto>();
        _app.MapGet("/filtered/created", () => TypedResults.Created("/filtered/orders/1", WebData.Orders()[0])).WithApiShape<WebOrderDto>();
        _app.MapGet("/filtered/customers", () => new[] { new WebCustomerDto { Name = "an", Email = "an@x" } }).WithApiShape();
        _app.MapGet("/unfiltered/orders", () => WebData.Orders());

        var group = _app.MapGroup("/group").WithApiShape<WebOrderDto>();
        group.MapGet("/orders", () => WebData.Orders());
        group.MapGet("/stream", () => WebData.Stream());

        _app.MapControllers();
        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task Minimal_api_writes_the_fields_from_the_query_string()
    {
        var json = await GetJsonAsync("/minimal/orders?fields=id,customer[name],lines[sku]");
        Assert.Equal("""[{"id":1,"customer":{"name":"an"},"lines":[{"sku":"A"},{"sku":"B"}]},{"id":2,"customer":null,"lines":[]}]""", json);
    }

    [Fact]
    public async Task Minimal_api_writes_every_field_when_none_are_named()
    {
        var json = JsonNode.Parse(await GetJsonAsync("/minimal/orders"))!;
        Assert.Equal("an@x", (string?)json[0]!["customer"]!["email"]);
        Assert.Equal(2, (int?)json[0]!["lines"]![1]!["qty"]);
        Assert.Null(json[0]!["secret"]);
    }

    [Fact]
    public async Task Minimal_api_joins_repeated_field_parameters()
    {
        var json = await GetJsonAsync("/minimal/orders?fields=id&fields=code");
        Assert.Equal("""[{"id":1,"code":"O-1"},{"id":2,"code":"O-2"}]""", json);
    }

    [Fact]
    public async Task Minimal_api_streams_async_sequences()
    {
        var json = await GetJsonAsync("/minimal/orders/stream?fields=id");
        Assert.Equal("[" + string.Join(',', Enumerable.Range(1, 50).Select(id => $$"""{"id":{{id}}}""")) + "]", json);
    }

    [Fact]
    public async Task Minimal_api_keeps_the_status_code_and_a_fixed_expression()
    {
        var response = await _client.PostAsync("/minimal/orders?fields=customer", null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("""{"id":1,"code":"O-1"}""", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Minimal_api_writes_null_and_infers_dto_types()
    {
        Assert.Equal("null", await GetJsonAsync("/minimal/nothing"));
        Assert.Equal("""[{"name":"an"}]""", await GetJsonAsync("/minimal/dtos?fields=name"));
    }

    [Fact]
    public async Task Malformed_expressions_return_problem_details()
    {
        foreach (var path in new[] { "/minimal/orders?fields=id[", "/mvc/orders?fields=id[" })
        {
            var response = await _client.GetAsync(path);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
            var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
            Assert.Equal("The field selection is invalid.", (string?)problem["title"]);
            Assert.Equal(400, (int?)problem["status"]);
        }
    }

    [Fact]
    public async Task Filter_shapes_entities_as_the_attribute_dto()
    {
        var json = await GetJsonAsync("/mvc/orders?fields=id,customer[name]");
        Assert.Equal("""[{"id":1,"customer":{"name":"an"}},{"id":2,"customer":null}]""", json);

        Assert.Equal("""{"id":1,"code":"O-1"}""", await GetJsonAsync("/mvc/orders/1?fields=id,code"));
    }

    [Fact]
    public async Task Filter_leaves_requests_without_fields_to_the_formatters()
    {
        var json = JsonNode.Parse(await GetJsonAsync("/mvc/orders"))!;
        Assert.Equal("s1", (string?)json[0]!["secret"]);
    }

    [Fact]
    public async Task Filter_uses_the_attribute_default_fields()
    {
        Assert.Equal("""[{"id":1},{"id":2}]""", await GetJsonAsync("/mvc/orders/ids"));
        Assert.Equal("""[{"code":"O-1"},{"code":"O-2"}]""", await GetJsonAsync("/mvc/orders/ids?fields=code"));
    }

    [Fact]
    public async Task Filter_infers_the_dto_type_and_skips_where_asked()
    {
        Assert.Equal("""[{"name":"an"}]""", await GetJsonAsync("/mvc/customers?fields=name"));

        var skipped = JsonNode.Parse(await GetJsonAsync("/mvc/customers/raw?fields=name"))!;
        Assert.Equal("an@x", (string?)skipped[0]!["email"]);
    }

    [Fact]
    public async Task Filter_ignores_error_results_and_other_media_types()
    {
        var notFound = await _client.GetAsync("/mvc/orders/404?fields=id");
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        Assert.Contains("\"secret\"", await notFound.Content.ReadAsStringAsync());

        using var request = new HttpRequestMessage(HttpMethod.Get, "/mvc/orders/1?fields=id");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/csv"));
        var csv = await _client.SendAsync(request);
        Assert.Contains("\"secret\"", await csv.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Endpoint_filter_shapes_only_the_endpoints_it_is_added_to()
    {
        Assert.Equal("""[{"id":1,"customer":{"name":"an"}},{"id":2,"customer":null}]""",
            await GetJsonAsync("/filtered/orders?fields=id,customer[name]"));

        var unfiltered = JsonNode.Parse(await GetJsonAsync("/unfiltered/orders?fields=id"))!;
        Assert.Equal("s1", (string?)unfiltered[0]!["secret"]);
    }

    [Fact]
    public async Task Endpoint_filter_leaves_requests_without_fields_alone()
    {
        var json = JsonNode.Parse(await GetJsonAsync("/filtered/orders"))!;
        Assert.Equal("s1", (string?)json[0]!["secret"]);
    }

    [Fact]
    public async Task Endpoint_filter_unwraps_ok_results_and_uses_default_fields()
    {
        Assert.Equal("""{"id":2}""", await GetJsonAsync("/filtered/orders/2"));
        Assert.Equal("""{"code":"O-2"}""", await GetJsonAsync("/filtered/orders/2?fields=code"));
    }

    [Fact]
    public async Task Endpoint_filter_leaves_other_results_untouched()
    {
        var missing = await _client.GetAsync("/filtered/missing?fields=id");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Contains("\"secret\"", await missing.Content.ReadAsStringAsync());

        var created = await _client.GetAsync("/filtered/created?fields=id");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("/filtered/orders/1", created.Headers.Location!.OriginalString);
        Assert.Contains("\"secret\"", await created.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Endpoint_filter_infers_dto_types_and_rejects_malformed_expressions()
    {
        Assert.Equal("""[{"name":"an"}]""", await GetJsonAsync("/filtered/customers?fields=name"));

        var response = await _client.GetAsync("/filtered/orders?fields=id[");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Group_filter_applies_to_every_endpoint_in_the_group()
    {
        Assert.Equal("""[{"id":1},{"id":2}]""", await GetJsonAsync("/group/orders?fields=id"));
        Assert.Equal("[" + string.Join(',', Enumerable.Range(1, 50).Select(id => $$"""{"code":"O-{{id}}"}""")) + "]",
            await GetJsonAsync("/group/stream?fields=code"));
    }

    private async Task<string> GetJsonAsync(string path)
    {
        var response = await _client.GetAsync(path);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return body;
    }
}

[ApiController]
[Route("mvc/orders")]
[ApiShape(typeof(WebOrderDto))]
public sealed class WebOrdersController : ControllerBase
{
    [HttpGet]
    public List<WebOrder> GetAll() => WebData.Orders();

    [HttpGet("{id:int}")]
    public ActionResult<WebOrder> Get(int id) => WebData.Orders().FirstOrDefault(order => order.Id == id) is { } order ? order : NotFound();

    [HttpGet("404")]
    public IActionResult Missing() => NotFound(WebData.Orders()[0]);

    [HttpGet("ids")]
    [ApiShape(typeof(WebOrderDto), DefaultFields = "id")]
    public List<WebOrder> Ids() => WebData.Orders();
}

[ApiController]
[Route("mvc/customers")]
public sealed class WebCustomersController : ControllerBase
{
    [HttpGet]
    public WebCustomerDto[] GetAll() => [new() { Name = "an", Email = "an@x" }];

    [HttpGet("raw")]
    [SkipApiShape]
    public WebCustomerDto[] Raw() => [new() { Name = "an", Email = "an@x" }];
}

public sealed class WebOrder
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Secret { get; set; } = "";
    public WebCustomer? Customer { get; set; }
    public List<WebLine> Lines { get; set; } = [];
}

public sealed class WebCustomer
{
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
}

public sealed class WebLine
{
    public string Sku { get; set; } = "";
    public int Qty { get; set; }
}

public sealed class WebOrderDto
{
    public int Id { get; set; }
    public string? Code { get; set; }
    public WebCustomerDto? Customer { get; set; }
    public List<WebLineDto>? Lines { get; set; }
}

public sealed class WebCustomerDto
{
    public string? Name { get; set; }
    public string? Email { get; set; }
}

public sealed class WebLineDto
{
    public string? Sku { get; set; }
    public int Qty { get; set; }
}

internal static class WebData
{
    public static List<WebOrder> Orders() =>
    [
        new()
        {
            Id = 1, Code = "O-1", Secret = "s1", Customer = new() { Name = "an", Email = "an@x" },
            Lines = [new() { Sku = "A", Qty = 1 }, new() { Sku = "B", Qty = 2 }],
        },
        new() { Id = 2, Code = "O-2", Secret = "s2" },
    ];

    public static async IAsyncEnumerable<WebOrder> Stream()
    {
        for (var id = 1; id <= 50; id++)
        {
            if (id % 10 == 0)
                await Task.Yield();
            yield return new WebOrder { Id = id, Code = $"O-{id}" };
        }
    }
}
