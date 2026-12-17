using System.Collections;
using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ApiShape.AspNetCore;

/// <summary>
/// Writes the selected fields of a value (or of each item of a collection) straight to the response body as JSON,
/// shaped by a DTO's contract, without creating the DTOs. Works as a minimal API <see cref="IResult"/> and as an MVC
/// <see cref="IActionResult"/>. A malformed field expression produces a 400 problem details response.
/// </summary>
public sealed class SelectedJsonResult : IResult, IActionResult, IStatusCodeHttpResult, IContentTypeHttpResult, IValueHttpResult
{
    private const string JsonContentType = "application/json; charset=utf-8";
    private static readonly ConcurrentDictionary<Type, Func<SelectedJsonResult, WriteContext, Task>> AsyncSequenceWriters = new();

    /// <param name="value">A single source object, a collection or an <see cref="IAsyncEnumerable{T}"/> of them, or null.</param>
    /// <param name="targetType">The DTO type whose JSON contract shapes each object.</param>
    /// <param name="fieldExpression">The fields to write; when null they are read from the query string.</param>
    /// <param name="statusCode">The response status code; 200 when null.</param>
    public SelectedJsonResult(object? value, Type targetType, string? fieldExpression = null, int? statusCode = null)
    {
        ArgumentNullException.ThrowIfNull(targetType);
        if (!FieldSelector.IsValidTargetType(targetType))
            throw new ArgumentException($"'{targetType}' must be a concrete class with a public parameterless constructor.", nameof(targetType));

        Value = value;
        TargetType = targetType;
        FieldExpression = fieldExpression;
        StatusCode = statusCode;
    }

    public object? Value { get; }
    public Type TargetType { get; }
    public string? FieldExpression { get; }
    public int? StatusCode { get; }
    public string ContentType => JsonContentType;

    /// <summary>Minimal APIs: serializes with the options configured through <c>ConfigureHttpJsonOptions</c>.</summary>
    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var options = httpContext.RequestServices.GetService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>()?.Value.SerializerOptions;
        return ExecuteCoreAsync(httpContext, options ?? new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    /// <summary>MVC: serializes with the options configured through <c>AddJsonOptions</c>.</summary>
    public Task ExecuteResultAsync(ActionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var options = context.HttpContext.RequestServices.GetService<IOptions<Microsoft.AspNetCore.Mvc.JsonOptions>>()?.Value.JsonSerializerOptions;
        return ExecuteCoreAsync(context.HttpContext, options ?? new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    private async Task ExecuteCoreAsync(HttpContext httpContext, JsonSerializerOptions jsonOptions)
    {
        var services = httpContext.RequestServices;
        var selector = (services.GetService<ApiShaper>()
            ?? throw new InvalidOperationException($"{nameof(ApiShaper)} is not registered. Call services.AddApiShape().")).Selector;
        var webOptions = services.GetService<IOptions<ApiShapeWebOptions>>()?.Value ?? new ApiShapeWebOptions();
        var expression = FieldExpression ?? SelectionTarget.ReadFieldExpression(httpContext.Request, webOptions)
            ?? webOptions.DefaultFieldExpression ?? "|i";

        try
        {
            selector.ValidateFieldExpression(expression);
        }
        catch (FormatException exception)
        {
            await WriteInvalidExpressionAsync(httpContext, exception.Message);
            return;
        }

        var response = httpContext.Response;
        response.StatusCode = StatusCode ?? StatusCodes.Status200OK;
        response.ContentType = JsonContentType;

        var writerOptions = new JsonWriterOptions { Encoder = jsonOptions.Encoder, Indented = jsonOptions.WriteIndented };
#if NET9_0_OR_GREATER
        writerOptions.IndentCharacter = jsonOptions.IndentCharacter;
        writerOptions.IndentSize = jsonOptions.IndentSize;
        writerOptions.NewLine = jsonOptions.NewLine;
#endif
        var writer = new Utf8JsonWriter(response.BodyWriter, writerOptions);
        await using (writer)
        {
            var context = new WriteContext(selector, writer, response, expression, jsonOptions, webOptions.FlushThresholdBytes, httpContext.RequestAborted);
            if (Value is null)
                writer.WriteNullValue();
            else if (!SelectionTarget.IsSequence(Value, TargetType))
                selector.WriteJson(writer, Value, TargetType, expression, jsonOptions);
            else if (Value is IEnumerable items)
                await WriteSequenceAsync(items, context);
            else
                await GetAsyncSequenceWriter(Value.GetType())(this, context);

            await writer.FlushAsync(httpContext.RequestAborted);
        }
    }

    private async Task WriteSequenceAsync(IEnumerable items, WriteContext context)
    {
        context.Writer.WriteStartArray();
        foreach (var item in items)
        {
            WriteItem(item, context);
            await FlushIfNeededAsync(context);
        }
        context.Writer.WriteEndArray();
    }

    private async Task WriteAsyncSequenceAsync<T>(WriteContext context)
    {
        context.Writer.WriteStartArray();
        await foreach (var item in ((IAsyncEnumerable<T>)Value!).WithCancellation(context.Aborted))
        {
            WriteItem(item, context);
            await FlushIfNeededAsync(context);
        }
        context.Writer.WriteEndArray();
    }

    private void WriteItem(object? item, WriteContext context)
    {
        if (item is null)
            context.Writer.WriteNullValue();
        else
            context.Selector.WriteJson(context.Writer, item, TargetType, context.Expression, context.JsonOptions);
    }

    /// <summary>Hands buffered output to the client so large collections are streamed rather than held in memory.</summary>
    private static async ValueTask FlushIfNeededAsync(WriteContext context)
    {
        // Not every pipe reports unflushed bytes (e.g. the .NET 8 test server); the writer's own buffer is counted always.
        var bodyWriter = context.Response.BodyWriter;
        var unflushed = bodyWriter.CanGetUnflushedBytes ? bodyWriter.UnflushedBytes : 0;
        if (context.Writer.BytesPending + unflushed < context.FlushThreshold)
            return;

        context.Writer.Flush();
        await context.Response.BodyWriter.FlushAsync(context.Aborted);
    }

    private static Func<SelectedJsonResult, WriteContext, Task> GetAsyncSequenceWriter(Type sequenceType)
        => AsyncSequenceWriters.GetOrAdd(SelectionTarget.GetElementType(sequenceType)!, static elementType =>
            typeof(SelectedJsonResult).GetMethod(nameof(WriteAsyncSequenceAsync), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .MakeGenericMethod(elementType)
                .CreateDelegate<Func<SelectedJsonResult, WriteContext, Task>>());

    private static async Task WriteInvalidExpressionAsync(HttpContext httpContext, string detail)
    {
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "The field selection is invalid.",
            Detail = detail,
        };

        httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
        if (httpContext.RequestServices.GetService<IProblemDetailsService>() is { } problemDetailsService
            && await problemDetailsService.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem }))
            return;

        await Results.Problem(problem).ExecuteAsync(httpContext);
    }

    private sealed record WriteContext(FieldSelector Selector, Utf8JsonWriter Writer, HttpResponse Response, string Expression,
        JsonSerializerOptions JsonOptions, int FlushThreshold, CancellationToken Aborted);
}

/// <summary>Factory methods for <see cref="SelectedJsonResult"/>, in the style of <see cref="Results"/>.</summary>
public static class ApiShapeResults
{
    /// <summary>
    /// Writes <paramref name="value"/> (an object or a collection of them) as <typeparamref name="TTarget"/>-shaped JSON with the
    /// fields from <paramref name="fieldExpression"/>, or from the query string when it is null.
    /// </summary>
    public static SelectedJsonResult Select<TTarget>(object? value, string? fieldExpression = null, int? statusCode = null)
        where TTarget : class, new()
        => new(value, typeof(TTarget), fieldExpression, statusCode);

    /// <summary>
    /// Writes <paramref name="value"/> shaped by its own type (or its element type, for a collection), with the fields from
    /// <paramref name="fieldExpression"/> or the query string. Use it when the value already is the DTO.
    /// </summary>
    /// <exception cref="ArgumentException">The DTO type cannot be inferred from <paramref name="value"/>.</exception>
    public static SelectedJsonResult Select(object value, string? fieldExpression = null, int? statusCode = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        var targetType = SelectionTarget.Infer(value)
            ?? throw new ArgumentException($"Cannot infer a DTO type from '{value.GetType()}'. Use {nameof(Select)}<TTarget>.", nameof(value));
        return new(value, targetType, fieldExpression, statusCode);
    }
}
