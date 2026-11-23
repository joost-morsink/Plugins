using System.Collections.Immutable;
using System.Text.Json;

namespace BitWizards.Licensing;

/// <summary>
/// The names of the limits, and the values of the free tier: **the one place** (decision 009). The names are also the names in the licence, which sets
/// the limits it lifts (<c>"limits": { "MAXIMUM_NUMBER_OF_PAGES": 5000 }</c>). The values here are the provisional initial ones of 009 and only apply without a licence.
/// </summary>
public static class Limits
{
    /// <summary>Pages in the document tree of Giki, including mounted pages.</summary>
    public const string MaximumNumberOfPages = "MAXIMUM_NUMBER_OF_PAGES";
    /// <summary>Triples in a graph that a run loads or produces.</summary>
    public const string MaximumNumberOfTriples = "MAXIMUM_NUMBER_OF_TRIPLES";
    /// <summary>Imports (federation) of a wiki; 0 is no federation.</summary>
    public const string MaximumNumberOfImports = "MAXIMUM_NUMBER_OF_IMPORTS";
    /// <summary>Assemblies that <c>asma</c> analyses.</summary>
    public const string MaximumNumberOfAssemblies = "MAXIMUM_NUMBER_OF_ASSEMBLIES";
    /// <summary>The report formats of <c>ks</c> that are on.</summary>
    public const string EnabledReportFormats = "ENABLED_REPORT_FORMATS";
    /// <summary>The <c>export</c> script and <c>giki export</c>.</summary>
    public const string ExportEnabled = "EXPORT_ENABLED";
    /// <summary>The kinds of revision that Giki.Web can show: <c>branch</c>, <c>tag</c>, <c>commit</c>.</summary>
    public const string RevspecAbilities = "REVSPEC_ABILITIES";

    /// <summary>The limits with their value in the free tier and what they count, in the order of this class.</summary>
    internal static IReadOnlyList<Limit> FreeTier { get; } =
    [
        new CountLimit(MaximumNumberOfPages, "pages", 50),
        new CountLimit(MaximumNumberOfTriples, "triples", 1000),
        new CountLimit(MaximumNumberOfImports, "imports", 0),
        new CountLimit(MaximumNumberOfAssemblies, "assemblies", 10),
        new ListLimit(EnabledReportFormats, "report formats", ["json"]),
        new FlagLimit(ExportEnabled, "export", false),
        new ListLimit(RevspecAbilities, "kinds of revision", ["branch"])
    ];
}

/// <summary>What is wrong when a limit is exceeded or a feature is off; never a silent truncation. Tools turn it into their own error and exit code 4.</summary>
public sealed record LimitExceeded(string Limit, string Message);

public sealed class LimitExceededException(LimitExceeded exceeded) : Exception(exceeded.Message)
{
    public LimitExceeded Exceeded { get; } = exceeded;
}

/// <summary>One named limit with its value.</summary>
public abstract record Limit(string Name, string Noun)
{
    /// <summary>The value as the licence writes it, for the status.</summary>
    public abstract string Describe();

    internal abstract Limit? With(JsonElement value);
}

/// <summary>A maximum number; <c>null</c> is unlimited.</summary>
public sealed record CountLimit(string Name, string Noun, long? Maximum) : Limit(Name, Noun)
{
    public override string Describe() => Maximum is { } m ? m.ToString() : "unlimited";

    /// <summary>The way to hand over a count: <c>null</c> when it is within the limit.</summary>
    public LimitExceeded? Check(long count, string source = Entitlements.FreeTierName)
        => Maximum is { } m && count > m
            ? new LimitExceeded(Name, $"{count} {Noun}, but {source} allows at most {m} (limit {Name}). {Entitlements.HowToGet}")
            : null;

    public void Require(long count, string source = Entitlements.FreeTierName)
    {
        if (Check(count, source) is { } exceeded) throw new LimitExceededException(exceeded);
    }

    internal override Limit? With(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => this with { Maximum = null },
        JsonValueKind.Number when value.TryGetInt64(out var n) && n >= 0 => this with { Maximum = n },
        _ => null
    };
}

/// <summary>A feature that is on or off.</summary>
public sealed record FlagLimit(string Name, string Noun, bool Enabled) : Limit(Name, Noun)
{
    public override string Describe() => Enabled ? "on" : "off";

    public LimitExceeded? Check(string source = Entitlements.FreeTierName)
        => Enabled ? null : new LimitExceeded(Name, $"The {Noun} is not available: {source} has it off (limit {Name}). {Entitlements.HowToGet}");

    public void Require(string source = Entitlements.FreeTierName)
    {
        if (Check(source) is { } exceeded) throw new LimitExceededException(exceeded);
    }

    internal override Limit? With(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => this with { Enabled = true },
        JsonValueKind.False => this with { Enabled = false },
        _ => null
    };
}

/// <summary>The values that are allowed, such as report formats; <c>null</c> is all of them.</summary>
public sealed record ListLimit(string Name, string Noun, IReadOnlyList<string>? Allowed) : Limit(Name, Noun)
{
    public override string Describe() => Allowed is null ? "all" : string.Join(", ", Allowed);

    public bool Allows(string item) => Allowed is null || Allowed.Contains(item, StringComparer.OrdinalIgnoreCase);

    public LimitExceeded? Check(string item, string source = Entitlements.FreeTierName)
        => Allows(item)
            ? null
            : new LimitExceeded(Name, $"'{item}' is not available among the {Noun}: {source} allows {Describe()} (limit {Name}). {Entitlements.HowToGet}");

    public void Require(string item, string source = Entitlements.FreeTierName)
    {
        if (Check(item, source) is { } exceeded) throw new LimitExceededException(exceeded);
    }

    internal override Limit? With(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null) return this with { Allowed = null };
        if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.String)) return null;
        return this with { Allowed = value.EnumerateArray().Select(e => e.GetString()!).ToArray() };
    }
}

/// <summary>
/// The limits that are in force in this process: the free tier, with what the licence sets. This is what code asks (<c>entitlements.Pages.Require(count)</c>).
/// <see cref="Free"/> is the default and needs no setup, so a library, a test or a language server that is not given anything is the free tier.
/// </summary>
public sealed class Entitlements
{
    public const string FreeTierName = "the free tier";

    /// <summary>The sentence that says how to get a licence, at the end of every message about a limit.</summary>
    public static string HowToGet { get; set; } = "A licence lifts this: see https://bit-wizards.nl.";

    private readonly ImmutableDictionary<string, Limit> _limits;

    private Entitlements(ImmutableDictionary<string, Limit> limits, string source)
    {
        _limits = limits;
        Source = source;
    }

    /// <summary>The free tier.</summary>
    public static Entitlements Free { get; } = new(Limits.FreeTier.ToImmutableDictionary(l => l.Name), FreeTierName);

    /// <summary>Who allows these limits, as the messages name it: <c>the free tier</c> or <c>the licence of Company</c>.</summary>
    public string Source { get; }

    public CountLimit Pages => Count(Limits.MaximumNumberOfPages);
    public CountLimit Triples => Count(Limits.MaximumNumberOfTriples);
    public CountLimit Imports => Count(Limits.MaximumNumberOfImports);
    public CountLimit Assemblies => Count(Limits.MaximumNumberOfAssemblies);
    public ListLimit ReportFormats => (ListLimit)_limits[Limits.EnabledReportFormats];
    public FlagLimit Export => (FlagLimit)_limits[Limits.ExportEnabled];
    public ListLimit Revisions => (ListLimit)_limits[Limits.RevspecAbilities];

    /// <summary>Every limit, in the order of <see cref="Limits"/>.</summary>
    public IEnumerable<Limit> All => Limits.FreeTier.Select(l => _limits[l.Name]);

    private CountLimit Count(string name) => (CountLimit)_limits[name];

    /// <summary>
    /// The limits as a licence sets them: a limit that is named replaces the value (<c>null</c> is unlimited), a limit that is not named stays what it is.
    /// A name that is not known, or a value of the wrong kind, is left out and reported in <paramref name="warnings"/>: a newer licence must still work on an older product.
    /// </summary>
    internal Entitlements With(JsonElement? limits, string source, List<string> warnings)
    {
        var result = _limits;
        if (limits is null) return new Entitlements(result, source);
        foreach (var property in limits.Value.EnumerateObject())
        {
            if (!result.TryGetValue(property.Name, out var limit))
                warnings.Add($"The licence names a limit that this version does not know: {property.Name}.");
            else if (limit.With(property.Value) is { } changed)
                result = result.SetItem(property.Name, changed);
            else
                warnings.Add($"The licence gives limit {property.Name} a value that does not fit it: {property.Value.GetRawText()}.");
        }
        return new Entitlements(result, source);
    }
}
