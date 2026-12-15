using System.Text.Json;
using ApiShape.Internal;

namespace ApiShape.Tests;

/// <summary>The compiled copy a hot plan switches to must produce exactly what the per-mapping copy produced.</summary>
public class CompiledCopyTests
{
    private const string AllFields = "|i";

    [Theory]
    [InlineData(AllFields)]
    [InlineData("Id,Name,Derived,Wrapped,Unwrapped,UnwrappedNull,Converted,Numbers,Inherited,Hidden,InitOnly,Point,MaybePoint")]
    [InlineData("Id,Lines[Sku,Qty],Point[X]")]
    public void Compiled_copy_matches_the_mapping_copy(string fields)
    {
        var selector = CreateSelector();
        var source = CompiledSource.Create();

        var before = Snapshot(selector.Select<CompiledSource, CompiledDto>(source, fields));
        Assert.False(selector.IsFlatCopyCompiled(fields, typeof(CompiledSource), typeof(CompiledDto)));

        for (var i = 0; i < FlatCopier.CompileAfter; i++)
            selector.Select<CompiledSource, CompiledDto>(source, fields);

        Assert.True(selector.IsFlatCopyCompiled(fields, typeof(CompiledSource), typeof(CompiledDto)));
        Assert.Equal(before, Snapshot(selector.Select<CompiledSource, CompiledDto>(source, fields)));
    }

    [Fact]
    public void Compiled_copy_reads_each_new_source()
    {
        var selector = CreateSelector();
        for (var i = 0; i < FlatCopier.CompileAfter * 2; i++)
        {
            var source = CompiledSource.Create();
            source.Id = i;
            source.Unwrapped = i % 2 == 0 ? i : null;
            var dto = selector.Select<CompiledSource, CompiledDto>(source, "Id,Unwrapped");
            Assert.Equal(i, dto.Id);
            Assert.Equal(i % 2 == 0 ? i : 0, dto.Unwrapped);
        }

        Assert.True(selector.IsFlatCopyCompiled("Id,Unwrapped", typeof(CompiledSource), typeof(CompiledDto)));
    }

    [Fact]
    public void Compiled_copy_works_for_non_public_types()
    {
        var selector = new FieldSelector();
        for (var i = 0; i < FlatCopier.CompileAfter + 1; i++)
        {
            var dto = selector.Select<PrivateSource, PrivateDto>(new PrivateSource { Id = i, Name = "n" }, "Id,Name");
            Assert.Equal(i, dto.Id);
            Assert.Equal("n", dto.Name);
        }

        Assert.True(selector.IsFlatCopyCompiled("Id,Name", typeof(PrivateSource), typeof(PrivateDto)));
    }

    [Fact]
    public void Compiled_copy_keeps_getter_exceptions()
    {
        var selector = new FieldSelector();
        for (var i = 0; i < FlatCopier.CompileAfter; i++)
            selector.Select<ThrowingSource, PrivateDto>(new ThrowingSource(), "Id");

        Assert.True(selector.IsFlatCopyCompiled("Id", typeof(ThrowingSource), typeof(PrivateDto)));
        var error = Assert.Throws<InvalidOperationException>(() => selector.Select<ThrowingSource, PrivateDto>(new ThrowingSource { Throw = true }, "Id"));
        Assert.Equal("boom", error.Message);
    }

    private static FieldSelector CreateSelector()
    {
        var options = new FieldSelectorOptions();
        options.AddConverter<DayOfWeek, string>(day => day.ToString().ToUpperInvariant());
        return new FieldSelector(options);
    }

    private static string Snapshot(CompiledDto dto) => JsonSerializer.Serialize(dto);

    private sealed class PrivateSource
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    private sealed class PrivateDto
    {
        public int Id { get; set; }
        public string? Name { get; set; }
    }

    private sealed class ThrowingSource
    {
        public bool Throw { get; set; }
        public int Id => Throw ? throw new InvalidOperationException("boom") : 1;
    }
}

public class CompiledBase
{
    public string Inherited { get; set; } = "base";
    public int Hidden { get; set; } = 1;
}

public class CompiledAnimal
{
    public string Kind { get; set; } = "animal";
}

public sealed class CompiledDog : CompiledAnimal
{
    public string Bark { get; set; } = "woof";
}

public class CompiledSource : CompiledBase
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public CompiledDog Derived { get; set; } = new();
    public int Wrapped { get; set; }
    public int? Unwrapped { get; set; }
    public int? UnwrappedNull { get; set; }
    public DayOfWeek Converted { get; set; }
    public List<int> Numbers { get; set; } = [];
    public new string Hidden { get; set; } = "hidden";
    public string InitOnly { get; set; } = "";
    public StructPoint Point { get; set; }
    public StructPoint? MaybePoint { get; set; }
    public List<CompiledLine> Lines { get; set; } = [];

    public static CompiledSource Create() => new()
    {
        Id = 7, Name = null, Wrapped = 3, Unwrapped = 4, UnwrappedNull = null, Converted = DayOfWeek.Monday,
        Numbers = [1, 2, 3], Inherited = "inherited", Hidden = "derived", InitOnly = "init",
        Point = new StructPoint { X = 1, Y = 2 }, MaybePoint = new StructPoint { X = 3, Y = 4 },
        Lines = [new() { Sku = "a", Qty = 1 }, new() { Sku = "b", Qty = 2 }],
    };
}

public class CompiledLine
{
    public string Sku { get; set; } = "";
    public int Qty { get; set; }
}

public class CompiledLineDto
{
    public string? Sku { get; set; }
    public int Qty { get; set; }
}

public class CompiledDtoBase
{
    public string? Inherited { get; set; }
}

public class CompiledDto : CompiledDtoBase
{
    public int Id { get; set; }
    public string? Name { get; set; } = "not copied";
    public CompiledAnimal? Derived { get; set; }
    public int? Wrapped { get; set; }
    public int Unwrapped { get; set; }
    public int UnwrappedNull { get; set; } = 99;
    public string? Converted { get; set; }
    public int[]? Numbers { get; set; }
    public string? Hidden { get; set; }
    public string? InitOnly { get; init; }
    public PointDto? Point { get; set; }
    public PointDto? MaybePoint { get; set; }
    public List<CompiledLineDto?>? Lines { get; set; }
}
