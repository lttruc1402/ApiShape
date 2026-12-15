namespace ApiShape.AspNetCore;

/// <summary>How HTTP requests choose fields.</summary>
public sealed class ApiShapeWebOptions
{
    /// <summary>The query string parameter that carries the field expression, as in <c>?fields=id,customer[name]</c>. Default <c>fields</c>.</summary>
    public string QueryParameterName { get; set; } = "fields";

    /// <summary>
    /// The expression used when a request names no fields. When null, <see cref="SelectedJsonResult"/> writes every field
    /// (<c>|i</c>) and <see cref="ApiShapeResultFilter"/> leaves the action result to the normal output formatters.
    /// </summary>
    public string? DefaultFieldExpression { get; set; }

    /// <summary>How many bytes a response buffers before it is flushed to the client while writing a collection. Default 16 KiB.</summary>
    public int FlushThresholdBytes { get; set; } = 16 * 1024;
}
