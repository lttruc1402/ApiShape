using System.Text;
using System.Text.Json;
namespace ApiShape.Tests;

public class StructPropertyTests
{
    private readonly FieldSelector _selector = new();

    public static TheoryData<string> Fields => ["Id,Point,MaybePoint", "Id,Point[X],MaybePoint[Y]"];

    [Theory]
    [MemberData(nameof(Fields))]
    public void Struct_properties_project_into_classes(string fields)
    {
        var dto = _selector.Select<StructSource, StructDto>(StructSource.Create(), fields);
        AssertProjected(dto.Id, dto.Point, dto.MaybePoint, wholeSelected: !fields.Contains('['));
    }

    [Theory]
    [MemberData(nameof(Fields))]
    public void Json_writer_projects_struct_properties(string fields)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            _selector.WriteJson<StructSource, StructDto>(writer, StructSource.Create(), fields, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        var expected = fields.Contains('[')
            ? """{"id":1,"point":{"x":3},"maybePoint":{"y":6}}"""
            : """{"id":1,"point":{"x":3,"y":4},"maybePoint":{"x":5,"y":6}}""";
        Assert.Equal(expected, Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public void Null_nullable_struct_projects_to_null()
    {
        var source = StructSource.Create();
        source.MaybePoint = null;
        Assert.Null(_selector.Select<StructSource, StructDto>(source, "MaybePoint").MaybePoint);
        Assert.Null(_selector.Select<StructSource, StructDto>(source, "MaybePoint[X]").MaybePoint);
    }

    [Fact]
    public void Same_struct_type_is_copied_as_a_value()
    {
        var dto = _selector.Select<StructSource, SameStructDto>(StructSource.Create(), "Point");
        Assert.Equal(new StructPoint { X = 3, Y = 4 }, dto.Point);
    }

    [Fact]
    public void Projecting_into_another_struct_type_is_refused()
    {
        var error = Assert.Throws<NotSupportedException>(() => _selector.Select<StructSource, OtherStructDto>(StructSource.Create(), "Point"));
        Assert.Contains("OtherStructDto.Point", error.Message);
        Assert.Contains("AddConverter<StructPoint, OtherPoint>", error.Message);
    }

    [Fact]
    public void Another_struct_type_works_with_a_converter()
    {
        var options = new FieldSelectorOptions();
        options.AddConverter<StructPoint, OtherPoint>(point => new OtherPoint { X = point.X * 10 });
        var dto = new FieldSelector(options).Select<StructSource, OtherStructDto>(StructSource.Create(), "Point");
        Assert.Equal(30, dto.Point.X);
    }

    [Fact]
    public void Scalar_structs_are_not_projected_into_classes()
    {
        // DateTime has readable properties but is a scalar to the caller: a same-named class property stays unmapped.
        var dto = _selector.Select<StructSource, StructDto>(StructSource.Create(), "Id,Created");
        Assert.Null(dto.Created);
    }

    private static void AssertProjected(int id, PointDto? point, PointDto? maybePoint, bool wholeSelected)
    {
        Assert.Equal(1, id);
        Assert.NotNull(point);
        Assert.NotNull(maybePoint);
        Assert.Equal(3, point.X);
        Assert.Equal(wholeSelected ? 4 : 0, point.Y);
        Assert.Equal(wholeSelected ? 5 : 0, maybePoint.X);
        Assert.Equal(6, maybePoint.Y);
    }
}

public struct StructPoint
{
    public int X { get; set; }
    public int Y { get; set; }
}

public struct OtherPoint
{
    public int X { get; set; }
}

public class PointDto
{
    public int X { get; set; }
    public int Y { get; set; }
}

public class CreatedDto
{
    public int Year { get; set; }
}

public class StructSource
{
    public int Id { get; set; }
    public StructPoint Point { get; set; }
    public StructPoint? MaybePoint { get; set; }
    public DateTime Created { get; set; }

    public static StructSource Create() => new()
    {
        Id = 1, Point = new StructPoint { X = 3, Y = 4 }, MaybePoint = new StructPoint { X = 5, Y = 6 }, Created = new DateTime(2026, 1, 1),
    };
}

public class StructDto
{
    public int Id { get; set; }
    public PointDto? Point { get; set; }
    public PointDto? MaybePoint { get; set; }
    public CreatedDto? Created { get; set; }
}

public class SameStructDto
{
    public StructPoint Point { get; set; }
}

public class OtherStructDto
{
    public OtherPoint Point { get; set; }
}
