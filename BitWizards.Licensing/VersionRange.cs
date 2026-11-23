namespace BitWizards.Licensing;

/// <summary>
/// An interval of versions in interval notation: <c>[0.1.0, 1)</c> is from 0.1.0 up to, not including, 1.0.0; a bracket <c>(</c> or <c>)</c> leaves the bound out,
/// and a bound that is left empty is open (<c>[1.0.0, )</c>). Versions are ordered as in semver, with pre-releases in order too: <c>1.0.0-preview</c> is inside <c>[0.1.0, 1)</c>,
/// which a NuGet range would not say (decision 009).
/// </summary>
public sealed class VersionRange
{
    private VersionRange(string text, SemVer? lower, bool lowerInclusive, SemVer? upper, bool upperInclusive)
    {
        Text = text;
        Lower = lower;
        LowerInclusive = lowerInclusive;
        Upper = upper;
        UpperInclusive = upperInclusive;
    }

    public string Text { get; }
    public SemVer? Lower { get; }
    public bool LowerInclusive { get; }
    public SemVer? Upper { get; }
    public bool UpperInclusive { get; }

    public static bool TryParse(string? text, out VersionRange range)
    {
        range = null!;
        if (text is null) return false;
        var trimmed = text.Trim();
        if (trimmed.Length < 3 || trimmed[0] is not ('[' or '(') || trimmed[^1] is not (']' or ')')) return false;
        var bounds = trimmed[1..^1].Split(',');
        if (bounds.Length != 2) return false;
        SemVer? lower = null, upper = null;
        if (bounds[0].Trim().Length > 0 && !SemVer.TryParse(bounds[0], out lower)) return false;
        if (bounds[1].Trim().Length > 0 && !SemVer.TryParse(bounds[1], out upper)) return false;
        range = new VersionRange(trimmed, lower, trimmed[0] == '[', upper, trimmed[^1] == ']');
        return true;
    }

    public static VersionRange Parse(string text)
        => TryParse(text, out var range) ? range : throw new FormatException($"'{text}' is not a version range such as [0.1.0, 1).");

    public bool Contains(SemVer version)
    {
        if (Lower is not null && (LowerInclusive ? version < Lower : version <= Lower)) return false;
        if (Upper is not null && (UpperInclusive ? version > Upper : version >= Upper)) return false;
        return true;
    }

    public override string ToString() => Text;
}
