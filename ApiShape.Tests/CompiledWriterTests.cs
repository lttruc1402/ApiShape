using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using ApiShape.Internal;

namespace ApiShape.Tests;

/// <summary>The compiled JSON and dictionary runs a hot plan switches to must write exactly what the leaf writers wrote.</summary>
public class CompiledWriterTests
{
    // Enough uses for every run in the plan, nested ones included, to cross the threshold.
    private const int Uses = FlatCopier.CompileAfter * 2;

    public static TheoryData<string> Expressions =>
    [
        "|i",
        "Int,NullInt,SomeInt,Long,Decimal,Double,Bool,Guid,Date,Offset,text_vn,NullText,Escaped",
        "Int,Customer[Name],text_vn,Lines[Sku,Qty],Decimal",
        "Wrapped,Unwrapped,UnwrappedNull,Day,Kind,Custom",
        "Zero,Empty,NullInt,NullText",
    ];

    public static IEnumerable<object[]> ExpressionsAndOptions()
    {
        string[] options = ["web", "whenNull", "whenDefault", "numbersAsStrings", "relaxedEscaping", "enumsAsStrings"];
        foreach (var expression in Expressions)
            foreach (var name in options)
                yield return [expression, name];
    }

    [Theory]
    [MemberData(nameof(ExpressionsAndOptions))]
    public void Compiled_json_matches_the_leaf_writers(string fields, string optionsName)
    {
        var options = CreateOptions(optionsName);
        var selector = CreateSelector();
        var source = WriterSource.Create();

        var before = Json(selector, source, fields, options);
        for (var i = 0; i < Uses; i++)
            Json(selector, source, fields, options);

        Assert.True(selector.AreJsonRunsCompiled(fields, typeof(WriterSource), typeof(WriterDto), options));
        Assert.Equal(before, Json(selector, source, fields, options));
    }

    [Theory]
    [InlineData("web")]
    [InlineData("whenNull")]
    [InlineData("whenDefault")]
    [InlineData("numbersAsStrings")]
    [InlineData("relaxedEscaping")]
    [InlineData("enumsAsStrings")]
    public void Json_matches_the_serializer_before_and_after_compiling(string optionsName)
    {
        var options = CreateOptions(optionsName);
        var selector = CreateSelector();
        var source = WriterSource.Create();
        // Every DTO property, in declaration order, so the serializer's output is the reference.
        const string fields = "Int,NullInt,SomeInt,Long,Decimal,Double,Bool,Guid,Date,Offset,text_vn,NullText,Escaped,Wrapped,Unwrapped,"
            + "UnwrappedNull,Day,Kind,Custom,Zero,Empty,Customer,Lines";
        var expected = JsonSerializer.Serialize(selector.Select<WriterSource, WriterDto>(source, fields), options);

        Assert.Equal(expected, Json(selector, source, fields, options));
        for (var i = 0; i < Uses; i++)
            Json(selector, source, fields, options);
        Assert.True(selector.AreJsonRunsCompiled(fields, typeof(WriterSource), typeof(WriterDto), options));
        Assert.Equal(expected, Json(selector, source, fields, options));
    }

    [Theory]
    [MemberData(nameof(Expressions))]
    public void Compiled_dictionary_matches_the_getters(string fields)
    {
        var selector = CreateSelector();
        var source = WriterSource.Create();

        var before = JsonSerializer.Serialize(selector.Select(source, fields));
        for (var i = 0; i < Uses; i++)
            selector.Select(source, fields);

        Assert.True(selector.AreDictionaryRunsCompiled(fields, typeof(WriterSource)));
        Assert.Equal(before, JsonSerializer.Serialize(selector.Select(source, fields)));
    }

    [Fact]
    public void Compiled_runs_read_each_new_source()
    {
        var selector = CreateSelector();
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        for (var i = 0; i < Uses; i++)
        {
            var source = WriterSource.Create();
            source.Int = i;
            source.NullInt = i % 2 == 0 ? i : null;
            Assert.Equal($$"""{"int":{{i}},"nullInt":{{(i % 2 == 0 ? i.ToString() : "null")}}}""", Json(selector, source, "Int,NullInt", options));

            var dictionary = selector.Select(source, "Int,NullInt");
            Assert.Equal(i, dictionary["Int"]);
            Assert.Equal(i % 2 == 0 ? i : null, dictionary["NullInt"]);
        }
    }

    [Fact]
    public void Compiled_dictionary_reads_struct_sources()
    {
        var selector = new FieldSelector();
        for (var i = 0; i < Uses; i++)
            Assert.Equal(i, selector.Select(new StructPoint { X = i, Y = 1 }, "X,Y")["X"]);

        Assert.True(selector.AreDictionaryRunsCompiled("X,Y", typeof(StructPoint)));
    }

    private static JsonSerializerOptions CreateOptions(string name) => name switch
    {
        "web" => new JsonSerializerOptions(JsonSerializerDefaults.Web),
        "whenNull" => new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull },
        "whenDefault" => new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault },
        "numbersAsStrings" => new JsonSerializerOptions { NumberHandling = JsonNumberHandling.WriteAsString },
        "relaxedEscaping" => new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping },
        "enumsAsStrings" => new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } },
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    private static FieldSelector CreateSelector()
    {
        var options = new FieldSelectorOptions();
        options.AddConverter<DayOfWeek, string>(day => day.ToString().ToLowerInvariant());
        return new FieldSelector(options);
    }

    private static string Json(FieldSelector selector, WriterSource source, string fields, JsonSerializerOptions options)
    {
        using var stream = new MemoryStream();
        // Values are escaped by the writer's encoder, as when the serializer writes to a writer.
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = options.Encoder }))
            selector.WriteJson<WriterSource, WriterDto>(writer, source, fields, options);
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}

public class WriterSource
{
    public int Int { get; set; }
    public int? NullInt { get; set; }
    public int? SomeInt { get; set; }
    public long Long { get; set; }
    public decimal Decimal { get; set; }
    public double Double { get; set; }
    public bool Bool { get; set; }
    public Guid Guid { get; set; }
    public DateTime Date { get; set; }
    public DateTimeOffset Offset { get; set; }
    public string? Text { get; set; }
    public string? NullText { get; set; }
    public string? Escaped { get; set; }
    public int Wrapped { get; set; }
    public int? Unwrapped { get; set; }
    public int? UnwrappedNull { get; set; }
    public DayOfWeek Day { get; set; }
    public DayOfWeek Kind { get; set; }
    public int Custom { get; set; }
    public int Zero { get; set; }
    public string Empty { get; set; } = "";
    public WriterCustomer Customer { get; set; } = new();
    public List<WriterLine> Lines { get; set; } = [];

    public static WriterSource Create() => new()
    {
        Int = 1, NullInt = null, SomeInt = 5, Long = long.MaxValue, Decimal = 12.50m, Double = 0.1, Bool = true,
        Guid = Guid.Parse("8a1f9f3e-0c3c-4b8e-9a51-6b7d5d1f2a10"), Date = new DateTime(2026, 12, 15, 1, 2, 3, DateTimeKind.Utc),
        Offset = new DateTimeOffset(2026, 12, 15, 1, 2, 3, TimeSpan.FromHours(7)), Text = "xin chào", NullText = null,
        Escaped = "<a href=\"x\">'&'</a>\u2028\uD83D\uDE00", Wrapped = 3, Unwrapped = 4, UnwrappedNull = null, Day = DayOfWeek.Friday,
        Kind = DayOfWeek.Monday, Custom = 9, Zero = 0, Empty = "",
        Customer = new WriterCustomer { Name = "an" },
        Lines = [new() { Sku = "a", Qty = 1 }, new() { Sku = "b", Qty = 0 }],
    };
}

public class WriterCustomer
{
    public string? Name { get; set; }
}

public class WriterLine
{
    public string? Sku { get; set; }
    public int Qty { get; set; }
}

public class WriterLineDto
{
    public string? Sku { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Qty { get; set; }
}

public class WriterCustomerDto
{
    public string? Name { get; set; }
}

public class WriterDto
{
    public int Int { get; set; }
    public int? NullInt { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? SomeInt { get; set; }

    public long Long { get; set; }
    public decimal Decimal { get; set; }
    public double Double { get; set; }
    public bool Bool { get; set; }
    public Guid Guid { get; set; }
    public DateTime Date { get; set; }
    public DateTimeOffset Offset { get; set; }

    [JsonPropertyName("text_vn")]
    public string? Text { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? NullText { get; set; }

    public string? Escaped { get; set; }
    public int? Wrapped { get; set; }
    public int Unwrapped { get; set; }
    public int UnwrappedNull { get; set; }
    public string? Day { get; set; }
    public DayOfWeek Kind { get; set; }

    [JsonConverter(typeof(HexConverter))]
    public int Custom { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Zero { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Empty { get; set; }

    public WriterCustomerDto? Customer { get; set; }
    public List<WriterLineDto?>? Lines { get; set; }
}

public sealed class HexConverter : JsonConverter<int>
{
    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();
    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteStringValue($"0x{value:x}");
}
