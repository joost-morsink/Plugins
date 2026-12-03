using System.Text.Json.Serialization;

namespace BitWizards.Licensing;

/// <summary>
/// The base of a product's limits class: it carries the licence it was read from, so that a check needs only the limit and what is checked
/// (<see cref="LimitChecks"/>), and when and for which versions that licence holds. The properties of the subclass, with their initialisers as the free tier,
/// are the limits; what is here is not one of them. A check made when the licence does not hold (<see cref="Problem"/>) is made against the free tier.
/// </summary>
public abstract class ProductLimits
{
    /// <summary>The licence these limits were read from; the free tier for an instance that was made by hand.</summary>
    [JsonIgnore]
    public Licence Licence { get; internal set; } = Licence.Free;

    /// <summary>When the licence ends (see <see cref="LicenceStatus.Expires"/>); <c>null</c> when it does not, and for the free tier.</summary>
    [JsonIgnore]
    public DateTimeOffset? Expires { get; internal set; }

    /// <summary>The versions that the licence covers for this product; <c>null</c> for the free tier, which covers all.</summary>
    [JsonIgnore]
    public VersionRange? Versions { get; internal set; }

    /// <summary>The version that is checked against <see cref="Versions"/>: that of the product, unless a part of it with a version of its own sets it.</summary>
    [JsonIgnore]
    public SemVer? Version { get; set; }

    /// <summary>The clock that <see cref="Expires"/> is read against; replaced in tests.</summary>
    [JsonIgnore]
    public TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>Why the licence does not hold at <paramref name="now"/> (it has expired, or the version is outside the range), or <c>null</c> when it does.</summary>
    public string? Problem(DateTimeOffset now)
    {
        var who = Licence.Source;
        if (Expires is { } expires && now > expires) return $"{who} expired on {expires:yyyy-MM-dd}";
        if (Versions is { } range && Version is { } version && !range.Contains(version))
            return $"{Licence.Status.Product} {version} is outside the range {range} that {who} covers";
        return null;
    }

    internal void Attach(Licence licence)
    {
        Licence = licence;
        if (!licence.Status.IsLicensed) return;
        Expires = licence.Status.Expires;
        Versions = VersionRange.TryParse(licence.Status.Range, out var range) ? range : null;
        Version = SemVer.TryParse(licence.Status.Version, out var version) ? version : null;
    }
}
