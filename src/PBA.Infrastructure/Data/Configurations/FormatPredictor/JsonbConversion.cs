using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// The InMemory provider can't map collections of values, and the service tests use InMemory, so jsonb
// columns go through an explicit JSON-string converter (jsonb on Npgsql, a string on InMemory). Same
// approach as ChannelMetricSnapshotConfiguration: the converter is the only read/write path, so default
// serializer options are self-consistent, and the comparer compares serialized forms.
internal static class JsonbConversion
{
    public static PropertyBuilder<TProperty> HasJsonbConversion<TProperty, TConcrete>(
        this PropertyBuilder<TProperty> property) where TConcrete : TProperty, new()
    {
        var converter = new ValueConverter<TProperty, string>(
            v => Serialize(v),
            v => Deserialize<TProperty, TConcrete>(v));
        var comparer = new ValueComparer<TProperty>(
            (a, b) => Serialize(a) == Serialize(b),
            v => Serialize(v).GetHashCode(),
            v => Deserialize<TProperty, TConcrete>(Serialize(v)));
        return property.HasColumnType("jsonb").IsRequired().HasConversion(converter, comparer);
    }

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, (JsonSerializerOptions?)null);

    private static TProperty Deserialize<TProperty, TConcrete>(string json) where TConcrete : TProperty, new() =>
        JsonSerializer.Deserialize<TConcrete>(json, (JsonSerializerOptions?)null) is { } value ? value : new TConcrete();
}
