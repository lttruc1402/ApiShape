using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ApiShape.AspNetCore;

namespace ApiShape.Tests;

/// <summary>
/// Field order of <see cref="SelectedJsonResult"/> responses, for a DTO large enough that frozen lookups use hash order:
/// whole-type responses must equal the serializer's output on every request, before and after the plan is compiled.
/// </summary>
public sealed class WebFieldOrderTests : IAsyncLifetime
{
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddApiShape(selector => selector.AddConverter<DayOfWeek, string>(day => day.ToString().ToLowerInvariant()));

        _app = builder.Build();
        _app.MapGet("/items", () => ApiShapeResults.Select<WriterDto>(Items()));
        _app.MapGet("/items/1", () => ApiShapeResults.Select<WriterDto>(Items()[0]));
        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task Responses_without_fields_match_the_serializer_on_every_request()
    {
        var expected = Expected(Items());
        for (var i = 0; i < 50; i++)
            Assert.Equal(expected, await GetAsync("/items"));
    }

    [Fact]
    public async Task Excluded_fields_keep_the_serializer_order()
    {
        var expected = JsonNode.Parse(Expected(Items()[0]))!.AsObject();
        expected.Remove("customer");
        expected.Remove("bool");
        for (var i = 0; i < 50; i++)
            Assert.Equal(expected.ToJsonString(HttpJsonOptions), await GetAsync("/items/1?fields=customer,bool|i"));
    }

    [Fact]
    public async Task Listed_fields_keep_the_order_the_client_asked_for()
    {
        for (var i = 0; i < 50; i++)
            Assert.Equal("""{"bool":true,"int":1,"day":"friday","customer":{"name":"an"}}""",
                await GetAsync("/items/1?fields=bool,int,day,customer[name]"));
    }

    private string Expected(object value)
    {
        var selector = _app.Services.GetRequiredService<FieldSelector>();
        var dtos = value is List<WriterSource> list
            ? (object)list.Select(item => selector.Select<WriterSource, WriterDto>(item, "|i")).ToList()
            : selector.Select<WriterSource, WriterDto>((WriterSource)value, "|i");
        return JsonSerializer.Serialize(dtos, HttpJsonOptions);
    }

    /// <summary>The options minimal APIs serialize with, which <see cref="SelectedJsonResult"/> also uses.</summary>
    private JsonSerializerOptions HttpJsonOptions
        => _app.Services.GetRequiredService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;

    private static List<WriterSource> Items() => [WriterSource.Create(), WriterSource.Create()];

    private async Task<string> GetAsync(string path)
    {
        var response = await _client.GetAsync(path);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return body;
    }
}
