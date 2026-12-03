namespace BitWizards.Licensing;

/// <summary>What the terms of a licence say about one version.</summary>
internal enum Coverage { Perpetual, Term, Expired, PreReleaseExpired, Outside }

/// <summary>
/// The versions and dates of a licence for one product, and the one rule that reads them (for the validator, and again for every check of a limit): a version in
/// the perpetual range is covered whatever <c>exp</c> says; otherwise one in the range of <c>products</c> is covered until <c>exp</c>. Every claim is optional.
/// A pre-release is also bound by <c>prerelease_until</c>, in either range.
/// </summary>
internal sealed record LicenceTerms(VersionRange? Range, VersionRange? Perpetual, DateTimeOffset? Exp, DateTimeOffset? PreReleaseUntil)
{
    /// <summary>How <paramref name="version"/> is covered at <paramref name="now"/>, and until when (<c>null</c>: no end), or since when it is not.</summary>
    public (Coverage Coverage, DateTimeOffset? Until) For(SemVer version, DateTimeOffset now)
    {
        var perpetual = Perpetual?.Contains(version) == true;
        DateTimeOffset? until = null;
        if (!perpetual)
        {
            if (Range?.Contains(version) != true) return (Coverage.Outside, null);
            if (now > Exp) return (Coverage.Expired, Exp);
            until = Exp;
        }

        if (version.IsPreRelease && PreReleaseUntil is { } preRelease)
        {
            if (now > preRelease) return (Coverage.PreReleaseExpired, preRelease);
            if (until is not { } earlier || preRelease < earlier) until = preRelease;
        }

        return (perpetual ? Coverage.Perpetual : Coverage.Term, until);
    }
}
