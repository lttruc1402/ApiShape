using System.Text;
using System.Text.Json;

namespace ApiShape.Tests;

public class TypedMappingTests
{
    private readonly FieldSelector _selector;

    public TypedMappingTests()
    {
        var options = new FieldSelectorOptions();
        options.AddConverter<int, long>(value => value * 10L);
        options.AddConverter<DayOfWeek, string>(value => value.ToString().ToLowerInvariant());
        options.AddConverter<string, int>(value => value.Length);
        _selector = new FieldSelector(options);
    }

    [Fact]
    public void Nullable_values_are_wrapped_and_unwrapped()
    {
        var result = _selector.Select<Source, Target>(new Source { Wrap = 2, Unwrap = 3 }, "Wrap,Unwrap");
        Assert.Equal(2, result.Wrap);
        Assert.Equal(3, result.Unwrap);

        Assert.Equal(0, _selector.Select<Source, Target>(new Source { Unwrap = null }, "Unwrap").Unwrap);
        Assert.Equal("""{"Wrap":2,"Unwrap":0}""", WriteJson(new Source { Wrap = 2, Unwrap = null }, "Wrap,Unwrap"));
    }

    [Fact]
    public void Registered_converters_apply_to_value_and_reference_types()
    {
        var source = new Source { Widen = 4, Day = DayOfWeek.Monday, Text = "abc" };
        var result = _selector.Select<Source, Target>(source, "Widen,Day,Text");
        Assert.Equal(40L, result.Widen);
        Assert.Equal("monday", result.Day);
        Assert.Equal(3, result.Text);
        Assert.Equal("""{"Widen":40,"Day":"monday","Text":3}""", WriteJson(source, "Widen,Day,Text"));
    }

    [Fact]
    public void Null_sources_skip_the_converter_and_store_the_default()
    {
        var result = _selector.Select<Source, Target>(new Source { Text = null }, "Text");
        Assert.Equal(0, result.Text);
        Assert.Equal("""{"Text":0}""", WriteJson(new Source { Text = null }, "Text"));
    }

    [Fact]
    public void Converters_assigned_by_hand_still_work()
    {
        var options = new FieldSelectorOptions();
        options.TypeConverters[new TypeConversionKey(typeof(int), typeof(long))] = value => (long)(int)value + 1;
        var selector = new FieldSelector(options);
        Assert.Equal(5L, selector.Select<Source, Target>(new Source { Widen = 4 }, "Widen").Widen);
    }

    private string WriteJson(Source source, string fields)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            _selector.WriteJson<Source, Target>(writer, source, fields);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public class Source
    {
        public int Wrap { get; set; }
        public int? Unwrap { get; set; }
        public int Widen { get; set; }
        public DayOfWeek Day { get; set; }
        public string? Text { get; set; }
    }

    public class Target
    {
        public int? Wrap { get; set; }
        public int Unwrap { get; set; }
        public long Widen { get; set; }
        public string? Day { get; set; }
        public int Text { get; set; }
    }
}
