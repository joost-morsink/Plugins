using System.Text.Json;
using System.Text.Json.Nodes;

namespace BitWizards.Licensing;

/// <summary>Why the limits are what they are.</summary>
public enum LicenceKind
{
    /// <summary>A valid licence that covers this product and version.</summary>
    Licensed,
    /// <summary>No licence was found: the free tier, and nothing is said about it.</summary>
    NoLicence,
    /// <summary>The licence does not name this product, in <c>products</c> or in <c>perpetual</c>.</summary>
    ProductNotLicensed,
    /// <summary>The version of the product is outside the licensed range.</summary>
    OutsideRange,
    /// <summary>The version is a pre-release and the licence only covers pre-releases until a date that has passed.</summary>
    PreReleaseExpired,
    /// <summary>The licence has an expiry date (<c>exp</c>) that has passed, and the version is not in the perpetual range.</summary>
    Expired,
    /// <summary>A licence was found but cannot be used: malformed, not signed by a known key, a version that is not semver.</summary>
    Invalid
}

/// <summary>The outcome of looking at the licence: which kind, for whom, what to say, and where it came from.</summary>
public sealed record LicenceStatus(LicenceKind Kind, string Product, string Version)
{
    public bool IsLicensed => Kind == LicenceKind.Licensed;
    public string? Company { get; init; }
    /// <summary>The range of <c>products</c> for this product, as written in the licence: valid until <see cref="TermExpires"/>.</summary>
    public string? Range { get; init; }
    /// <summary>The range of <c>perpetual</c> for this product, as written in the licence: it does not end; <c>null</c> when there is no perpetual licence.</summary>
    public string? Perpetual { get; init; }
    /// <summary>When <see cref="Range"/> ends (the <c>exp</c> claim); <c>null</c> when it does not, or there is no such range.</summary>
    public DateTimeOffset? TermExpires { get; init; }
    /// <summary>The ranges and dates as read, for the checks that are made later; <c>null</c> when there are none.</summary>
    internal LicenceTerms? Terms { get; init; }
    /// <summary>The versions that the licence covers for this product, in words; <c>null</c> when it names none.</summary>
    public string? Covers
    {
        get
        {
            var term = Range is null ? null : TermExpires is { } end ? $"{Range} until {end:yyyy-MM-dd}" : Range;
            var perpetual = Perpetual is null ? null : $"perpetual {Perpetual}";
            return term is null ? perpetual : perpetual is null ? term : $"{term}; {perpetual}";
        }
    }
    /// <summary>
    /// When the licence ends for this version: <c>exp</c> unless the version is in the perpetual range, and for a pre-release also <c>prerelease_until</c>,
    /// the earlier of them; <c>null</c> when it does not.
    /// </summary>
    public DateTimeOffset? Expires { get; init; }
    /// <summary>Where the licence was read from (a file, an environment variable...).</summary>
    public string? Origin { get; init; }
    /// <summary>What was wrong, for <see cref="LicenceKind.Invalid"/> and the others that run as the free tier; <c>null</c> when nothing is.</summary>
    public string? Problem { get; init; }
    /// <summary>A line for a licence that works but ends soon (decision 009); never changes the exit code.</summary>
    public string? Warning { get; init; }
    /// <summary>
    /// The line that a tool writes on every run: <c>Licence: Free</c>, or <c>Licence: Commercial, licensed to Company</c>. The limits are not in it, the <c>licence</c> command shows those.
    /// </summary>
    public string Summary => IsLicensed ? "Licence: Commercial" + (Company is { Length: > 0 } ? $", licensed to {Company}" : "") : "Licence: Free";

    /// <summary>
    /// The lines that a tool writes to its error output at startup: why it runs as the free tier when that is a surprise (not when there is no licence),
    /// and the warning. Empty for a plain licence or no licence.
    /// </summary>
    public IEnumerable<string> StartupLines
    {
        get
        {
            if (Problem is not null) yield return $"Licence: {Problem}";
            if (Warning is not null) yield return $"Licence: {Warning}";
        }
    }
}

/// <summary>
/// The status, and the limits that the licence sets as the token wrote them (merged: the shared ones, with those for the product on top). Without a licence
/// there are none, and the limits class of a product has its defaults: the free tier. A product reads its own class with <see cref="ReadLimits{T}"/>.
/// </summary>
public sealed class Licence
{
    public const string FreeTierName = "the free tier";

    public Licence(LicenceStatus status, string source, JsonObject limits)
    {
        Status = status;
        Source = source;
        Limits = limits;
    }

    /// <summary>The free tier, for code that is not given a licence (libraries, tests, the language server).</summary>
    public static Licence Free { get; } = new(new LicenceStatus(LicenceKind.NoLicence, "", ""), FreeTierName, []);

    /// <summary>The free tier because of <paramref name="status"/>.</summary>
    public static Licence FreeBecause(LicenceStatus status) => new(status, FreeTierName, []);

    public LicenceStatus Status { get; }

    /// <summary>Who allows the limits, as the messages name it: <c>the free tier</c> or <c>the licence of Company</c>.</summary>
    public string Source { get; }

    /// <summary>The limits of the token, for this product, as written in it.</summary>
    public JsonObject Limits { get; }

    /// <summary>The limits as the class of a product has them: its defaults with what the licence names (<see cref="LicenceJson"/>).</summary>
    public LimitsResult<T> ReadLimits<T>(JsonSerializerOptions? options = null) where T : ProductLimits, new()
    {
        var (value, notes) = LicenceLimits.Read(typeof(T), Limits, options);
        var limits = (T)value;
        limits.Attach(this);
        return new LimitsResult<T>(limits, notes);
    }

    /// <summary>The same, for a host that knows the type of limits of its tool only as a <see cref="Type"/>.</summary>
    public LimitsResult<object> ReadLimits(Type type, JsonSerializerOptions? options = null)
    {
        var (value, notes) = LicenceLimits.Read(type, Limits, options);
        if (value is ProductLimits limits) limits.Attach(this);
        return new LimitsResult<object>(value, notes);
    }
}
