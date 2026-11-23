using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace BitWizards.Licensing;

/// <summary>How the limits of a token are read into the limits class of a product.</summary>
public static class LicenceJson
{
    /// <summary>Names are the ones the class gives them (use <c>[JsonPropertyName("MAXIMUM_NUMBER_OF_PAGES")]</c>, or options of your own through <see cref="Licence.ReadLimits{T}"/>), compared without regard to case; enums are text.</summary>
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };
}

/// <summary>The limits of a product as read from a licence, and what in the token did not fit them.</summary>
public sealed record LimitsResult<T>(T Value, IReadOnlyList<string> Notes);

/// <summary>
/// A product's limits class is any class with a public parameterless constructor whose property initialisers are the **free tier**; a licence names what it lifts
/// (<c>{ "maximumNumberOfPages": 5000, "export": true, "maximumNumberOfImports": null }</c>) and the rest stays as the class has it. A property that is nullable
/// can say unlimited with <c>null</c>. Reading is by System.Text.Json, so attributes (<c>JsonPropertyName</c>, <c>JsonIgnore</c>...) work.
/// </summary>
internal static class LicenceLimits
{
    /// <summary>
    /// Reads the limits onto the defaults of <paramref name="type"/>. A name that the class does not have, or a value that does not fit its property, is left out and
    /// is a note (a newer licence must still work on an older product); the other limits of the licence still apply.
    /// </summary>
    public static (object Value, IReadOnlyList<string> Notes) Read(Type type, JsonObject limits, JsonSerializerOptions? options)
    {
        options ??= LicenceJson.Options;
        var notes = new List<string>();
        var defaults = Activator.CreateInstance(type) ?? throw new InvalidOperationException($"{type} needs a public parameterless constructor for its limits.");
        if (limits.Count == 0) return (defaults, notes);

        var known = (JsonSerializer.SerializeToNode(defaults, type, options) as JsonObject)?.Select(p => p.Key).ToList() ?? [];
        var accepted = new JsonObject();
        foreach (var (name, value) in limits)
        {
            var match = known.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                notes.Add($"The licence names a limit that this version does not know: {name}.");
                continue;
            }
            var trial = (JsonObject)accepted.DeepClone();
            trial[match] = value?.DeepClone();
            try
            {
                JsonSerializer.Deserialize(trial, type, options);
                accepted[match] = value?.DeepClone();
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
            {
                notes.Add($"The licence gives limit {name} a value that does not fit it: {value?.ToJsonString() ?? "null"}.");
            }
        }
        return (JsonSerializer.Deserialize(accepted, type, options) ?? defaults, notes);
    }
}
