using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace RDPManager.Storage;

public static class StorageJson
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    /// <summary>A data file encrypted for the current Windows user (settings.json; library.json uses <see cref="LibraryMigration.Format"/>).</summary>
    public static DocumentFormat Encrypted { get; } = new(Options) { Encrypted = true };

    private static JsonSerializerOptions CreateOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(RemoveComputedProperties);
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            TypeInfoResolver = resolver,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        options.MakeReadOnly();
        return options;
    }

    // Computed, get-only properties (DisplayName, DisplayAddress...) are not data: don't write them.
    // (Positional record properties have init setters, so they are kept.)
    private static void RemoveComputedProperties(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        for (var i = typeInfo.Properties.Count - 1; i >= 0; i--)
        {
            if (typeInfo.Properties[i].Set is null)
            {
                typeInfo.Properties.RemoveAt(i);
            }
        }
    }
}
