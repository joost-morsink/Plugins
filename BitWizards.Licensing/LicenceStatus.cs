namespace BitWizards.Licensing;

/// <summary>Why the limits are what they are.</summary>
public enum LicenceKind
{
    /// <summary>A valid licence that covers this product and version.</summary>
    Licensed,
    /// <summary>No licence was found: the free tier, and nothing is said about it.</summary>
    NoLicence,
    /// <summary>The licence does not name this product.</summary>
    ProductNotLicensed,
    /// <summary>The version of the product is outside the licensed range.</summary>
    OutsideRange,
    /// <summary>The version is a pre-release and the licence only covers pre-releases until a date that has passed.</summary>
    PreReleaseExpired,
    /// <summary>A licence was found but cannot be used: malformed, not signed by a known key, a version that is not semver.</summary>
    Invalid
}

/// <summary>The outcome of looking at the licence: which kind, for whom, what to say, and where it came from.</summary>
public sealed record LicenceStatus(LicenceKind Kind, string Product, string Version)
{
    public bool IsLicensed => Kind == LicenceKind.Licensed;
    public string? Company { get; init; }
    /// <summary>The range of the licence for this product, as written in it.</summary>
    public string? Range { get; init; }
    /// <summary>Where the licence was read from (a file, an environment variable...).</summary>
    public string? Origin { get; init; }
    /// <summary>What was wrong, for <see cref="LicenceKind.Invalid"/> and the others that run as the free tier; <c>null</c> when nothing is.</summary>
    public string? Problem { get; init; }
    /// <summary>A line for a licence that works but ends soon (decision 009); never changes the exit code.</summary>
    public string? Warning { get; init; }
    /// <summary>Things in a valid licence that this version does not understand (unknown limits).</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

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
            foreach (var note in Notes) yield return $"Licence: {note}";
        }
    }
}

/// <summary>The status and the limits that follow from it.</summary>
public sealed record Licence(LicenceStatus Status, Entitlements Entitlements);
