using System.Collections;
using System.Text.Json;

namespace ApiShape.AspNetCore;

/// <summary>
/// The field selector of an ASP.NET Core app, registered as a singleton by
/// <see cref="Microsoft.Extensions.DependencyInjection.ApiShapeServiceCollectionExtensions.AddApiShape"/> and used by
/// <see cref="SelectedJsonResult"/> and the filters. Inject it to shape values yourself, e.g. to cache shaped JSON.
/// </summary>
/// <remarks>
/// It wraps its own <see cref="FieldSelector"/>, so a <see cref="FieldSelector"/> the app registers for other purposes
/// never changes how responses are shaped, and the other way round. JSON is written with the app's JSON options
/// (<c>ConfigureHttpJsonOptions</c>) unless other options are passed.
/// </remarks>
public sealed class ApiShaper
{
    /// <param name="options">
    /// The selector options; when null, field names are camelCase like ASP.NET Core's JSON. The options are read once,
    /// here: later changes to them have no effect.
    /// </param>
    /// <param name="jsonOptions">The JSON options used when a call passes none; when null, the web defaults.</param>
    public ApiShaper(FieldSelectorOptions? options = null, JsonSerializerOptions? jsonOptions = null)
    {
        Selector = new FieldSelector(options ?? CreateDefaultOptions());
        JsonOptions = jsonOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
    }

    /// <summary>The selector behind this shaper, for the members not repeated here.</summary>
    public FieldSelector Selector { get; }

    /// <summary>The JSON options used when a call passes none.</summary>
    public JsonSerializerOptions JsonOptions { get; }

    /// <summary>Selector options whose field names are camelCase, like ASP.NET Core's JSON.</summary>
    public static FieldSelectorOptions CreateDefaultOptions()
        => new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase.ConvertName };

    /// <inheritdoc cref="FieldSelector.ValidateFieldExpression(string)"/>
    public void ValidateFieldExpression(string fieldExpression) => Selector.ValidateFieldExpression(fieldExpression);

    /// <inheritdoc cref="FieldSelector.Select{TSource}(TSource, string)"/>
    public Dictionary<string, object?> Select<TSource>(TSource source, string fieldExpression)
        where TSource : notnull
        => Selector.Select(source, fieldExpression);

    /// <inheritdoc cref="FieldSelector.Select{TSource, TTarget}(TSource, string)"/>
    public TTarget Select<TSource, TTarget>(TSource source, string fieldExpression)
        where TSource : notnull
        where TTarget : class, new()
        => Selector.Select<TSource, TTarget>(source, fieldExpression);

    /// <inheritdoc cref="FieldSelector.SelectBatch{TSource, TTarget}(IReadOnlyCollection{TSource}, string)"/>
    public List<TTarget> SelectBatch<TSource, TTarget>(IReadOnlyCollection<TSource> sources, string fieldExpression)
        where TSource : notnull
        where TTarget : class, new()
        => Selector.SelectBatch<TSource, TTarget>(sources, fieldExpression);

    /// <inheritdoc cref="FieldSelector.WriteJson{TSource, TTarget}(Utf8JsonWriter, TSource, string, JsonSerializerOptions?)"/>
    public void WriteJson<TSource, TTarget>(Utf8JsonWriter writer, TSource source, string fieldExpression, JsonSerializerOptions? options = null)
        where TSource : notnull
        where TTarget : class, new()
        => Selector.WriteJson<TSource, TTarget>(writer, source, fieldExpression, options ?? JsonOptions);

    /// <inheritdoc cref="FieldSelector.WriteJson(Utf8JsonWriter, object, Type, string, JsonSerializerOptions?)"/>
    public void WriteJson(Utf8JsonWriter writer, object source, Type targetType, string fieldExpression, JsonSerializerOptions? options = null)
        => Selector.WriteJson(writer, source, targetType, fieldExpression, options ?? JsonOptions);

    /// <inheritdoc cref="FieldSelector.WriteJsonArray{TSource, TTarget}(Utf8JsonWriter, IEnumerable{TSource}, string, JsonSerializerOptions?)"/>
    public void WriteJsonArray<TSource, TTarget>(Utf8JsonWriter writer, IEnumerable<TSource> sources, string fieldExpression, JsonSerializerOptions? options = null)
        where TTarget : class, new()
        => Selector.WriteJsonArray<TSource, TTarget>(writer, sources, fieldExpression, options ?? JsonOptions);

    /// <inheritdoc cref="FieldSelector.WriteJsonArray(Utf8JsonWriter, IEnumerable, Type, string, JsonSerializerOptions?)"/>
    public void WriteJsonArray(Utf8JsonWriter writer, IEnumerable sources, Type targetType, string fieldExpression, JsonSerializerOptions? options = null)
        => Selector.WriteJsonArray(writer, sources, targetType, fieldExpression, options ?? JsonOptions);

    /// <summary>
    /// The JSON of <paramref name="source"/> shaped as <typeparamref name="TTarget"/>, as UTF-8 bytes: ready to cache and to
    /// return with <c>Results.Bytes(bytes, "application/json")</c>.
    /// </summary>
    public byte[] ToJsonBytes<TSource, TTarget>(TSource source, string fieldExpression, JsonSerializerOptions? options = null)
        where TSource : notnull
        where TTarget : class, new()
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        var effective = options ?? JsonOptions;
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = effective.Encoder, Indented = effective.WriteIndented }))
            Selector.WriteJson<TSource, TTarget>(writer, source, fieldExpression, effective);
        return buffer.WrittenSpan.ToArray();
    }
}
