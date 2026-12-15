#if !NET
// .NET Framework has no DateOnly; DateTime takes the same constructor arguments.
using DateOnly = System.DateTime;
#endif
using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace ApiShape.Tests;

/// <summary>Paths that still box value types by design; they must stay correct.</summary>
public class BoxedPathTests
{
    private readonly FieldSelector _selector = new();

    [Fact]
    public void Dictionary_projection_keeps_value_types()
    {
        var source = new Entity { Id = 7, Price = 1.5m, When = new DateOnly(2026, 1, 2), Maybe = null, Day = DayOfWeek.Friday };
        var result = _selector.Select(source, "Id,Price,When,Maybe,Day,Items[Qty]");

        Assert.Equal(7, result["Id"]);
        Assert.Equal(1.5m, result["Price"]);
        Assert.Equal(new DateOnly(2026, 1, 2), result["When"]);
        Assert.Null(result["Maybe"]);
        Assert.Equal(DayOfWeek.Friday, result["Day"]);
        var items = Assert.IsAssignableFrom<IEnumerable<Dictionary<string, object?>?>>(result["Items"]);
        Assert.Equal([2, 3], items.Select(item => item!["Qty"]));
    }

    [Fact]
    public void Struct_sources_are_read_at_the_top_level()
    {
        var source = new StructEntity { Id = 4, Name = "s" };
        var dto = _selector.Select<StructEntity, EntityDto>(source, "Id,Name");
        Assert.Equal(4, dto.Id);
        Assert.Equal("s", dto.Name);

        Assert.Equal(4, _selector.Select(source, "Id")["Id"]);
        Assert.Equal("""[{"Id":4,"Name":"s"}]""", WriteJsonArray<StructEntity, EntityDto>([source], "Id,Name"));
    }

    [Fact]
    public void Struct_collection_properties_are_projected()
    {
        var source = new Entity { Frozen = [new Item { Qty = 5 }, new Item { Qty = 6 }] };

        var dto = _selector.Select<Entity, EntityDto>(source, "Frozen[Qty]");
        Assert.Equal([5, 6], dto.Frozen!.Select(item => item!.Qty));

        var whole = _selector.Select<Entity, EntityDto>(source, "Frozen");
        Assert.Equal([5, 6], whole.Frozen!.Select(item => item!.Qty));

        Assert.Equal("""{"Frozen":[{"Qty":5},{"Qty":6}]}""", WriteJson(source, "Frozen[Qty]"));
        Assert.Equal([5, 6], ((IEnumerable<Dictionary<string, object?>?>)_selector.Select(source, "Frozen[Qty]")["Frozen"]!).Select(item => item!["Qty"]));
    }

    [Fact]
    public void Default_struct_collections_are_written_as_empty()
    {
        var source = new Entity { Frozen = default };
        Assert.Empty(_selector.Select<Entity, EntityDto>(source, "Frozen[Qty]").Frozen!);
        Assert.Equal("""{"Frozen":[]}""", WriteJson(source, "Frozen[Qty]"));
    }

    [Fact]
    public void Collections_convert_into_struct_collection_types()
    {
        var source = new Entity { Numbers = [1, 2, 3] };
        var dto = _selector.Select<Entity, EntityDto>(source, "Numbers,NumbersMemory,NumbersImmutable");
        Assert.Equal([1, 2, 3], dto.Numbers!);
        Assert.Equal([1, 2, 3], dto.NumbersMemory.ToArray());
        Assert.Equal([1, 2, 3], dto.NumbersImmutable.ToArray());

        Assert.Equal("""{"NumbersImmutable":[1,2,3]}""", WriteJson(source, "NumbersImmutable"));
    }

    [Fact]
    public void Contract_should_serialize_predicates_see_unboxed_values()
    {
        List<object?> seen = [];
        var options = new JsonSerializerOptions
        {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver
            {
                Modifiers =
                {
                    typeInfo =>
                    {
                        if (typeInfo.Type != typeof(EntityDto))
                            return;
                        foreach (var property in typeInfo.Properties.Where(property => property.Name is "Id" or "Price"))
                        {
                            property.ShouldSerialize = (_, value) =>
                            {
                                seen.Add(value);
                                return value is int and > 5 || value is decimal and > 0;
                            };
                        }
                    },
                },
            },
        };

        Assert.Equal("""{"Id":7}""", WriteJson(new Entity { Id = 7, Price = 0 }, "Id,Price", options));
        Assert.Equal("""{"Price":2.5}""", WriteJson(new Entity { Id = 1, Price = 2.5m }, "Id,Price", options));
        Assert.Equal([7, 0m, 1, 2.5m], seen);
    }

    private string WriteJson(Entity source, string fields, JsonSerializerOptions? options = null)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            _selector.WriteJson<Entity, EntityDto>(writer, source, fields, options);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private string WriteJsonArray<TSource, TTarget>(TSource[] sources, string fields) where TTarget : class, new()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            _selector.WriteJsonArray<TSource, TTarget>(writer, sources, fields);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public class Item
    {
        public int Qty { get; set; }
    }

    public class ItemDto
    {
        public int Qty { get; set; }
    }

    public struct StructEntity
    {
        public int Id { get; set; }
        public string? Name { get; set; }
    }

    public class Entity
    {
        public int Id { get; set; }
        public decimal Price { get; set; }
        public DateOnly When { get; set; }
        public int? Maybe { get; set; }
        public DayOfWeek Day { get; set; }
        public List<Item> Items { get; set; } = [new() { Qty = 2 }, new() { Qty = 3 }];
        public ImmutableArray<Item> Frozen { get; set; } = [];
        public List<int> Numbers { get; set; } = [];
        public List<int> NumbersMemory => Numbers;
        public List<int> NumbersImmutable => Numbers;
    }

    public class EntityDto
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public decimal Price { get; set; }
        public List<ItemDto?>? Frozen { get; set; }
        public int[]? Numbers { get; set; }
        public Memory<int> NumbersMemory { get; set; }
        public ImmutableArray<int> NumbersImmutable { get; set; }
    }
}
