using ApiShape.AspNetCore;
using ApiShape.Example.Models;
using Microsoft.AspNetCore.Mvc;

namespace ApiShape.Example.Controllers;

/// <summary>
/// MVC: actions return entities as usual. The filter registered with AddApiShapeFilter() writes them as OrderDto-shaped
/// JSON with the fields from ?fields=, or the default fields when there is none.
/// </summary>
[ApiController]
[Route("mvc/orders")]
[ApiShape(typeof(OrderDto))]
public sealed class OrdersController(OrderStore store) : ControllerBase
{
    // GET /mvc/orders?fields=id,code,customer[name]
    [HttpGet]
    public IReadOnlyList<Order> GetAll() => store.All();

    // GET /mvc/orders/3           -> {"id":3,"code":"SO-0003"} (DefaultFields)
    // GET /mvc/orders/3?fields=id,lines[sku,quantity]
    [HttpGet("{id:int}")]
    [ApiShape(typeof(OrderDto), DefaultFields = "id,code")]
    public ActionResult<Order> Get(int id) => store.Find(id) is { } order ? order : NotFound();

    // Opt out: the action's own value goes through the normal formatters, ?fields= or not.
    [HttpGet("{id:int}/summary")]
    [SkipApiShape]
    public IActionResult Summary(int id)
        => store.Find(id) is { } order ? Ok(new { order.Id, order.Code, LineCount = order.Lines.Count }) : NotFound();
}
