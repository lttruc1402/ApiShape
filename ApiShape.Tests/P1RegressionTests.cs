namespace ApiShape.Tests;

public class P1RegressionTests
{
    [Fact]
    public void Expression_cache_is_bounded()
    {
        var selector = new FieldSelector(new FieldSelectorOptions { MaxCachedExpressions = 8 });
        for (var i = 0; i < 100; i++)
            _ = selector.Select<Animal, AnimalDto>(new Animal { Name = "a" }, $"Name,Unknown{i}");

        Assert.Equal(8, selector.CachedExpressionCount);
        Assert.Equal("a", selector.Select<Animal, AnimalDto>(new Animal { Name = "a" }, "Name,Unknown99").Name);
    }

    [Fact]
    public void Expression_cache_can_be_disabled()
    {
        var selector = new FieldSelector(new FieldSelectorOptions { MaxCachedExpressions = 0 });
        _ = selector.Select<Animal, AnimalDto>(new Animal(), "Name");
        Assert.Equal(0, selector.CachedExpressionCount);
    }

    [Fact]
    public void Options_changed_after_construction_have_no_effect()
    {
        var options = new FieldSelectorOptions();
        var selector = new FieldSelector(options);
        options.FieldSeparator = ';';
        options.TypeConverters.Add(new TypeConversionKey(typeof(int), typeof(string)), value => "converted");

        var result = selector.Select<Animal, AnimalDto>(new Animal { Name = "a", Legs = 4 }, "Name,Legs");
        Assert.Equal("a", result.Name);
        Assert.Null(result.Legs);
    }

    [Fact]
    public void Converters_are_scoped_to_their_selector()
    {
        var options = new FieldSelectorOptions();
        options.AddConverter<int, string>(legs => $"{legs} legs");
        var withConverter = new FieldSelector(options);
        var withoutConverter = new FieldSelector();

        var source = new Animal { Legs = 4 };
        Assert.Equal("4 legs", withConverter.Select<Animal, AnimalDto>(source, "Legs").Legs);
        Assert.Null(withoutConverter.Select<Animal, AnimalDto>(source, "Legs").Legs);
    }

    [Theory]
    [InlineData(' ')]
    [InlineData('|')]
    public void Invalid_delimiters_are_rejected(char separator)
    {
        Assert.Throws<ArgumentException>(() => new FieldSelector(new FieldSelectorOptions { FieldSeparator = separator }));
    }

    [Fact]
    public void Duplicate_delimiters_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new FieldSelector(new FieldSelectorOptions { NestedFieldStartDelimiter = ',' }));
    }

    [Fact]
    public void Every_overload_maps_derived_properties_of_the_runtime_type()
    {
        var selector = new FieldSelector();
        Animal[] animals = [new Dog { Name = "rex", Breed = "corgi" }, new Animal { Name = "cat" }, new Dog { Name = "max", Breed = "pug" }];

        Assert.Equal("corgi", selector.Select<Animal, AnimalDto>(animals[0], "Name,Breed").Breed);
        Assert.Equal("corgi", selector.Select<Animal, AnimalDto>(animals[0], ["Name", "Breed"]).Breed);

        var byExpression = selector.SelectBatch<Animal, AnimalDto>(animals, "Name,Breed");
        var byNames = selector.SelectBatch<Animal, AnimalDto>(animals, ["Name", "Breed"]);
        foreach (var batch in new[] { byExpression, byNames })
        {
            Assert.Equal(["rex", "cat", "max"], batch.Select(item => item.Name));
            Assert.Equal(["corgi", null, "pug"], batch.Select(item => item.Breed));
        }
    }

    [Fact]
    public void Interface_typed_sources_are_mapped_by_runtime_type()
    {
        var selector = new FieldSelector();
        IAnimal[] animals = [new Dog { Name = "rex", Breed = "corgi" }];
        var result = selector.SelectBatch<IAnimal, AnimalDto>(animals, "Name,Breed|i");
        Assert.Null(result[0].Name);
        Assert.Null(result[0].Breed);
        Assert.Equal("rex", selector.SelectBatch<IAnimal, AnimalDto>(animals, "Name")[0].Name);
    }

    [Theory]
    [InlineData("Name|x")]
    [InlineData("Name|")]
    [InlineData("Name|i|i")]
    public void Unknown_suffix_throws_FormatException(string expression)
    {
        var selector = new FieldSelector();
        Assert.Throws<FormatException>(() => selector.Select<Animal, AnimalDto>(new Animal(), expression));
    }

    [Fact]
    public void Exclusion_suffix_without_fields_selects_everything()
    {
        var selector = new FieldSelector();
        var result = selector.Select<Animal, AnimalDto>(new Animal { Name = "a" }, "|i");
        Assert.Equal("a", result.Name);
    }

    public interface IAnimal { string? Name { get; } }
    public class Animal : IAnimal { public string? Name { get; set; } public int Legs { get; set; } }
    public class Dog : Animal { public string? Breed { get; set; } }
    public class AnimalDto { public string? Name { get; set; } public string? Breed { get; set; } public string? Legs { get; set; } }
}
