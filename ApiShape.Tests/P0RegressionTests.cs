namespace ApiShape.Tests;

public class P0RegressionTests
{
    private readonly FieldSelector _selector = new();

    [Fact]
    public void Source_with_static_property_can_be_mapped()
    {
        var result = _selector.Select<WithStatic, Target>(new WithStatic { Id = 7 }, "Id");
        Assert.Equal(7, result.Id);
    }

    [Fact]
    public void Target_with_indexer_can_be_mapped()
    {
        var result = _selector.Select<Source, WithIndexer>(new Source { Id = 3 }, "Id");
        Assert.Equal(3, result.Id);
    }

    [Fact]
    public void Private_source_property_is_not_exposed()
    {
        var result = _selector.Select<Source, SecretTarget>(new Source(), "Secret");
        Assert.Null(result.Secret);
    }

    [Fact]
    public void Private_source_property_is_not_exposed_when_excluding()
    {
        var result = _selector.Select<Source, SecretTarget>(new Source(), "Id|i");
        Assert.Null(result.Secret);
    }

    [Fact]
    public void Private_target_setter_is_not_written()
    {
        var result = _selector.Select<Source, PrivateSetterTarget>(new Source { Id = 5 }, "Id");
        Assert.Equal(0, result.Id);
    }

    [Fact]
    public void Incompatible_property_types_are_skipped_instead_of_throwing()
    {
        var result = _selector.Select<Source, LongAgeTarget>(new Source { Age = 5, Id = 2 }, "Age,Id");
        Assert.Equal(0, result.Age);
        Assert.Equal(2, result.Id);
    }

    [Fact]
    public void Incompatible_property_types_are_skipped_in_batch_and_string_array_overloads()
    {
        var batch = _selector.SelectBatch<Source, LongAgeTarget>([new Source { Age = 5 }], "Age");
        Assert.Equal(0, batch[0].Age);
        var single = _selector.Select<Source, LongAgeTarget>(new Source { Age = 5 }, ["Age"]);
        Assert.Equal(0, single.Age);
    }

    [Fact]
    public void Nullable_source_maps_to_non_nullable_target()
    {
        Assert.Equal(0, _selector.Select<Source, NonNullableTarget>(new Source { Optional = null }, "Optional").Optional);
        Assert.Equal(4, _selector.Select<Source, NonNullableTarget>(new Source { Optional = 4 }, "Optional").Optional);
    }

    [Fact]
    public void Nested_selection_on_different_class_types_still_works()
    {
        var source = new Source { Address = new Address { City = "HCM", Street = "Le Loi" } };
        var result = _selector.Select<Source, Target>(source, "Address[City]");
        Assert.Equal("HCM", result.Address!.City);
        Assert.Null(result.Address.Street);
    }

    [Fact]
    public void Nested_selection_on_value_type_property_copies_the_value()
    {
        var source = new Source { Id = 9, Point = new Point { X = 1, Y = 2 } };
        var result = _selector.Select<Source, Target>(source, "Id[Name],Point[X]");
        Assert.Equal(9, result.Id);
        Assert.Equal(new Point { X = 1, Y = 2 }, result.Point);
    }

    [Theory]
    [InlineData("[Id")]
    [InlineData("Tags[[x]]")]
    [InlineData("Id]")]
    [InlineData("Address[City]]")]
    [InlineData("Address[City")]
    [InlineData("Address[City] [Street]")]
    [InlineData("Id,[Name]")]
    public void Malformed_expression_throws_FormatException(string expression)
    {
        Assert.Throws<FormatException>(() => _selector.Select<Source, Target>(new Source(), expression));
        Assert.Throws<FormatException>(() => _selector.Select(new Source(), expression));
    }

    [Theory]
    [InlineData("Address[City],Id")]
    [InlineData(" Address [ City , Street ] , Id ")]
    [InlineData("Address[]")]
    public void Well_formed_nested_expressions_parse(string expression)
    {
        _ = _selector.Select<Source, Target>(new Source { Address = new Address() }, expression);
    }

    [Fact]
    public void PrepareMapping_rejects_struct_target()
    {
        Assert.Throws<ArgumentException>(() => _selector.PrepareMapping(typeof(Source), typeof(Point)));
    }

    [Fact]
    public void Dictionary_projection_does_not_expose_private_or_static_properties()
    {
        var result = _selector.Select(new WithStatic { Id = 1 }, "Id,Counter|i");
        Assert.Empty(result);
        var all = _selector.Select(new Source(), "Id|i");
        Assert.DoesNotContain("Secret", all.Keys);
    }

    public class Source
    {
        public int Id { get; set; }
        public int Age { get; set; }
        public int? Optional { get; set; }
        public Address? Address { get; set; }
        public Point Point { get; set; }
        public List<string>? Tags { get; set; }
        private string Secret { get; set; } = "s3cr3t";
        public override string ToString() => Secret;
    }

    public class Target
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public AddressDto? Address { get; set; }
        public Point Point { get; set; }
        public List<string>? Tags { get; set; }
    }

    public class Address { public string? City { get; set; } public string? Street { get; set; } }
    public class AddressDto { public string? City { get; set; } public string? Street { get; set; } }
    public record struct Point { public int X { get; set; } public int Y { get; set; } }

    public class WithStatic
    {
        public static int Counter { get; set; } = 1;
        public int Id { get; set; }
    }

    public class WithIndexer
    {
        public int Id { get; set; }
        public int this[int index] { get => index; set { } }
    }

    public class SecretTarget { public int Id { get; set; } public string? Secret { get; set; } }
    public class PrivateSetterTarget { public int Id { get; private set; } }
    public class LongAgeTarget { public long Age { get; set; } public int Id { get; set; } }
    public class NonNullableTarget { public int Optional { get; set; } }
}
