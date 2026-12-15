using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace ApiShape.Internal.Json;

/// <summary>Writes one copied property as a JSON property, the way the target DTO's contract would serialize it.</summary>
internal abstract class JsonLeafWriter
{
    /// <summary>Writes the property name and value, unless the field's ignore rule skips the value.</summary>
    public abstract void Write(Utf8JsonWriter writer, object source, in JsonPlannedField field);

    /// <summary>The target property type this writer writes.</summary>
    public abstract Type ValueType { get; }

    /// <summary>
    /// Whether the value is written with <see cref="Utf8JsonWriter"/>'s own methods when it is one of the primitives they
    /// cover: no custom converter, no number handling, no converter in the options for the type.
    /// </summary>
    public abstract bool WritesPrimitivesDirectly { get; }

    /// <summary>
    /// Creates a writer for <paramref name="mapping"/>, or returns null when the property's contract needs something only
    /// the serializer itself can apply (property-level number handling, a converter for another type).
    /// </summary>
    public static JsonLeafWriter? TryCreate(PropertyMapping mapping, JsonPropertyInfo property, JsonSerializerOptions options)
    {
        if (property.NumberHandling is not null)
            return null;

        var valueType = mapping.TargetSetter.Property.PropertyType;
        if (property.PropertyType != valueType)
            return null;

        var customConverter = property.CustomConverter is JsonConverterFactory factory
            ? factory.CreateConverter(valueType, options)
            : property.CustomConverter;
        if (customConverter is not null && customConverter.Type != valueType)
            return null;

        // Typed mappings hand over the value without boxing; the rest go through ReadMappedValue.
        var writerType = typeof(ITypedValueReader<>).MakeGenericType(valueType).IsInstanceOfType(mapping)
            ? typeof(TypedJsonLeafWriter<>).MakeGenericType(valueType)
            : typeof(MappedJsonLeafWriter<>).MakeGenericType(valueType);
        return (JsonLeafWriter)Activator.CreateInstance(writerType, mapping, customConverter, options)!;
    }
}

internal abstract class JsonLeafWriter<TValue> : JsonLeafWriter
{
    private readonly JsonConverter<TValue>? _customConverter;
    private readonly JsonTypeInfo<TValue> _typeInfo;
    private readonly JsonSerializerOptions _options;
    private readonly bool _writePrimitivesDirectly;

    protected JsonLeafWriter(JsonConverter? customConverter, JsonSerializerOptions options)
    {
        _customConverter = (JsonConverter<TValue>?)customConverter;
        _options = options;
        _typeInfo = (JsonTypeInfo<TValue>)options.GetTypeInfo(typeof(TValue));

        // Built-in primitive converters write exactly what Utf8JsonWriter writes, unless something overrides them.
        var underlyingType = Nullable.GetUnderlyingType(typeof(TValue));
        _writePrimitivesDirectly = customConverter is null
            // Only these flags change what is written; AllowReadingFromString (set by JsonSerializerDefaults.Web) only affects reading.
            && (options.NumberHandling & (JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowNamedFloatingPointLiterals)) == 0
            && !options.Converters.Any(converter => converter.CanConvert(typeof(TValue))
                || (underlyingType is not null && converter.CanConvert(underlyingType)));
    }

    protected abstract TValue Read(object source);

    public sealed override Type ValueType => typeof(TValue);

    public sealed override bool WritesPrimitivesDirectly => _writePrimitivesDirectly;

    public sealed override void Write(Utf8JsonWriter writer, object source, in JsonPlannedField field)
    {
        var value = Read(source);
        switch (field.IgnoreMode)
        {
            case JsonIgnoreMode.WhenNull when value is null:
            case JsonIgnoreMode.WhenDefault when EqualityComparer<TValue>.Default.Equals(value, default!):
                return;
            // Custom predicates only see the value; there is no DTO instance to pass.
            case JsonIgnoreMode.Custom when !field.CustomShouldSerialize!(null!, value):
                return;
        }

        writer.WritePropertyName(field.Name);
        if (_customConverter is not null)
        {
            if (value is null && !_customConverter.HandleNull)
                writer.WriteNullValue();
            else
                _customConverter.Write(writer, value, _options);
            return;
        }

        if (!_writePrimitivesDirectly || !TryWritePrimitive(writer, value))
            JsonSerializer.Serialize(writer, value, _typeInfo);
    }

    private static bool TryWritePrimitive(Utf8JsonWriter writer, TValue value)
    {
        // typeof checks fold away when TValue is a value type, leaving a single direct write.
        if (typeof(TValue) == typeof(int)) { writer.WriteNumberValue(Unsafe.As<TValue, int>(ref value)); return true; }
        if (typeof(TValue) == typeof(long)) { writer.WriteNumberValue(Unsafe.As<TValue, long>(ref value)); return true; }
        if (typeof(TValue) == typeof(decimal)) { writer.WriteNumberValue(Unsafe.As<TValue, decimal>(ref value)); return true; }
        if (typeof(TValue) == typeof(double)) { writer.WriteNumberValue(Unsafe.As<TValue, double>(ref value)); return true; }
        if (typeof(TValue) == typeof(bool)) { writer.WriteBooleanValue(Unsafe.As<TValue, bool>(ref value)); return true; }
        if (typeof(TValue) == typeof(Guid)) { writer.WriteStringValue(Unsafe.As<TValue, Guid>(ref value)); return true; }
        if (typeof(TValue) == typeof(DateTime)) { writer.WriteStringValue(Unsafe.As<TValue, DateTime>(ref value)); return true; }
        if (typeof(TValue) == typeof(DateTimeOffset)) { writer.WriteStringValue(Unsafe.As<TValue, DateTimeOffset>(ref value)); return true; }
        if (typeof(TValue) == typeof(int?))
        {
            if (Unsafe.As<TValue, int?>(ref value) is { } present) writer.WriteNumberValue(present); else writer.WriteNullValue();
            return true;
        }
        if (typeof(TValue) == typeof(long?))
        {
            if (Unsafe.As<TValue, long?>(ref value) is { } present) writer.WriteNumberValue(present); else writer.WriteNullValue();
            return true;
        }
        if (typeof(TValue) == typeof(decimal?))
        {
            if (Unsafe.As<TValue, decimal?>(ref value) is { } present) writer.WriteNumberValue(present); else writer.WriteNullValue();
            return true;
        }
        if (typeof(TValue) == typeof(double?))
        {
            if (Unsafe.As<TValue, double?>(ref value) is { } present) writer.WriteNumberValue(present); else writer.WriteNullValue();
            return true;
        }
        if (typeof(TValue) == typeof(bool?))
        {
            if (Unsafe.As<TValue, bool?>(ref value) is { } present) writer.WriteBooleanValue(present); else writer.WriteNullValue();
            return true;
        }
        if (typeof(TValue) == typeof(Guid?))
        {
            if (Unsafe.As<TValue, Guid?>(ref value) is { } present) writer.WriteStringValue(present); else writer.WriteNullValue();
            return true;
        }
        if (typeof(TValue) == typeof(DateTime?))
        {
            if (Unsafe.As<TValue, DateTime?>(ref value) is { } present) writer.WriteStringValue(present); else writer.WriteNullValue();
            return true;
        }
        if (typeof(TValue) == typeof(DateTimeOffset?))
        {
            if (Unsafe.As<TValue, DateTimeOffset?>(ref value) is { } present) writer.WriteStringValue(present); else writer.WriteNullValue();
            return true;
        }

        if (typeof(TValue) == typeof(string))
        {
            if (Unsafe.As<TValue, string?>(ref value) is { } text)
                writer.WriteStringValue(text);
            else
                writer.WriteNullValue();
            return true;
        }

        return false;
    }
}

/// <summary>Reads the value through a typed mapping, without boxing.</summary>
internal sealed class TypedJsonLeafWriter<TValue>(PropertyMapping mapping, JsonConverter? customConverter, JsonSerializerOptions options)
    : JsonLeafWriter<TValue>(customConverter, options)
{
    private readonly ITypedValueReader<TValue> _reader = (ITypedValueReader<TValue>)mapping;

    protected override TValue Read(object source) => _reader.ReadValue(source);
}

/// <summary>Reads a value the mapping can only produce boxed (converters set by hand, collection conversions).</summary>
internal sealed class MappedJsonLeafWriter<TValue>(PropertyMapping mapping, JsonConverter? customConverter, JsonSerializerOptions options)
    : JsonLeafWriter<TValue>(customConverter, options)
{
    // A null mapped into a non-nullable value type becomes its default, as the target setter would store it.
    protected override TValue Read(object source) => mapping.ReadMappedValue(source) is TValue value ? value : default!;
}
