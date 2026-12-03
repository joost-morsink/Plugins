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

    /// <summary>The versions that the licence covers until its expiry; <c>null</c> for the free tier (which covers all) and for a licence that is only perpetual.</summary>
    [JsonIgnore]
    public VersionRange? Versions { get; internal set; }

    /// <summary>The versions that the licence covers without an end; <c>null</c> when there is no perpetual licence.</summary>
    [JsonIgnore]
    public VersionRange? PerpetualVersions { get; internal set; }

    /// <summary>The version that is checked against <see cref="Versions"/> and <see cref="PerpetualVersions"/>: that of the product, unless a part of it with a version of its own sets it.</summary>
    [JsonIgnore]
    public SemVer? Version { get; set; }

    /// <summary>The clock that <see cref="Expires"/> is read against; replaced in tests.</summary>
    [JsonIgnore]
    public TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>Why the licence does not hold at <paramref name="now"/> (it has expired, or the version is outside the range), or <c>null</c> when it does.</summary>
    public string? Problem(DateTimeOffset now)
    {
        if (!Licence.Status.IsLicensed || Licence.Status.Terms is not { } terms || Version is not { } version) return null;
        var who = Licence.Source;
        var (coverage, until) = terms.For(version, now);
        return coverage switch
        {
            Coverage.Expired or Coverage.PreReleaseExpired => $"{who} expired on {until:yyyy-MM-dd}",
            Coverage.Outside => $"{Licence.Status.Product} {version} is outside the range {Licence.Status.Covers} that {who} covers",
            _ => null
        };
    }

    internal void Attach(Licence licence)
    {
        Licence = licence;
        if (!licence.Status.IsLicensed) return;
        Expires = licence.Status.Expires;
        Versions = licence.Status.Terms?.Range;
        PerpetualVersions = licence.Status.Terms?.Perpetual;
        Version = SemVer.TryParse(licence.Status.Version, out var version) ? version : null;
    }
}
