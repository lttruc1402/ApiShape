using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ApiShape.AspNetCore;

namespace ApiShape.Tests;

public class ApiShaperTests
{
    [Fact]
    public void AddApiShape_registers_one_shaper_and_no_field_selector()
    {
        using var provider = new ServiceCollection().AddApiShape().BuildServiceProvider();

        Assert.Same(provider.GetRequiredService<ApiShaper>(), provider.GetRequiredService<ApiShaper>());
        Assert.Null(provider.GetService<FieldSelector>());
    }

    [Fact]
    public void A_field_selector_the_app_registers_is_left_alone()
    {
        var own = new FieldSelector();
        using var provider = new ServiceCollection().AddSingleton(own).AddApiShape().BuildServiceProvider();

        Assert.Same(own, provider.GetRequiredService<FieldSelector>());
        Assert.NotSame(own, provider.GetRequiredService<ApiShaper>().Selector);

        // The app's selector keeps CLR names; the shaper's uses camelCase.
        var order = WebData.Orders()[0];
        Assert.Equal(["Id"], own.Select(order, "Id").Keys);
        Assert.Equal(["id"], provider.GetRequiredService<ApiShaper>().Select(order, "id").Keys);
    }

    [Fact]
    public void Default_shaper_uses_camel_case_names_and_web_json()
    {
        var shaper = new ApiShaper();
        var bytes = shaper.ToJsonBytes<WebOrder, WebOrderDto>(WebData.Orders()[0], "id,customer[name]");
        Assert.Equal("""{"id":1,"customer":{"name":"an"}}""", Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void Configured_selector_options_apply()
    {
        using var provider = new ServiceCollection()
            .AddApiShape(selector => selector.PropertyNamingPolicy = null)
            .BuildServiceProvider();
        Assert.Equal(["Code"], provider.GetRequiredService<ApiShaper>().Select(WebData.Orders()[0], "Code").Keys);
    }

    [Fact]
    public async Task Cached_bytes_equal_the_response_with_the_apps_json_options()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(json => json.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower);
        builder.Services.AddApiShape();
        await using var app = builder.Build();
        app.MapGet("/order", () => ApiShapeResults.Select<WebOrderDto>(WebData.Orders()[0]));
        app.MapGet("/cached", (ApiShaper shaper) =>
            Results.Bytes(shaper.ToJsonBytes<WebOrder, WebOrderDto>(WebData.Orders()[0], "id,lines[qty]"), "application/json"));
        await app.StartAsync();
        using var client = app.GetTestClient();

        var response = await client.GetStringAsync("/order?fields=id,lines[qty]");
        var cached = await client.GetStringAsync("/cached");

        Assert.Equal("""{"id":1,"lines":[{"qty":1},{"qty":2}]}""", response);
        Assert.Equal(response, cached);
    }
}
