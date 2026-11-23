using System.Globalization;

namespace BitWizards.Licensing;

/// <summary>
/// A semantic version (semver.org 2.0): ordered as the specification says, so <c>1.0.0-preview</c> is below <c>1.0.0</c>.
/// This is deliberately not the way NuGet orders ranges, which leaves pre-releases out of a range (see <see cref="VersionRange"/>).
/// </summary>
public sealed class SemVer : IComparable<SemVer>, IEquatable<SemVer>
{
    private readonly string[] _preRelease;

    public SemVer(int major, int minor, int patch, params string[] preRelease)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        _preRelease = preRelease;
    }

    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    public bool IsPreRelease => _preRelease.Length > 0;
    public string PreRelease => string.Join('.', _preRelease);

    /// <summary>The version without its pre-release part: the release that a pre-release leads up to.</summary>
    public SemVer Release => IsPreRelease ? new SemVer(Major, Minor, Patch) : this;

    /// <summary>
    /// Reads <c>1</c>, <c>1.2</c>, <c>1.2.3</c> and <c>1.2.3-preview.4</c>; build metadata (<c>+abc</c>) is dropped, as it does not count in the order.
    /// </summary>
    public static bool TryParse(string? text, out SemVer version)
    {
        version = null!;
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim();
        if (text.IndexOf('+') is var plus and >= 0) text = text[..plus];
        string[] pre = [];
        if (text.IndexOf('-') is var dash and >= 0)
        {
            pre = text[(dash + 1)..].Split('.');
            text = text[..dash];
            if (pre.Any(p => p.Length == 0 || !p.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))) return false;
        }
        var parts = text.Split('.');
        if (parts.Length is < 1 or > 3) return false;
        var numbers = new int[3];
        for (var i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])) return false;
        version = new SemVer(numbers[0], numbers[1], numbers[2], pre);
        return true;
    }

    public static SemVer Parse(string text)
        => TryParse(text, out var version) ? version : throw new FormatException($"'{text}' is not a semantic version.");

    public int CompareTo(SemVer? other)
    {
        if (other is null) return 1;
        var c = Major.CompareTo(other.Major);
        if (c == 0) c = Minor.CompareTo(other.Minor);
        if (c == 0) c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;
        // a version without a pre-release is above one with
        if (!IsPreRelease || !other.IsPreRelease) return other.IsPreRelease.CompareTo(IsPreRelease);
        for (var i = 0; i < Math.Min(_preRelease.Length, other._preRelease.Length); i++)
        {
            var a = _preRelease[i];
            var b = other._preRelease[i];
            var aNumber = a.All(char.IsAsciiDigit);
            var bNumber = b.All(char.IsAsciiDigit);
            c = (aNumber, bNumber) switch
            {
                (true, true) => CompareNumbers(a, b),
                (true, false) => -1, // numbers are below text
                (false, true) => 1,
                _ => string.CompareOrdinal(a, b)
            };
            if (c != 0) return c;
        }
        return _preRelease.Length.CompareTo(other._preRelease.Length);
    }

    // identifiers can be longer than a long: compare by length, then by digits
    private static int CompareNumbers(string a, string b)
    {
        a = a.TrimStart('0');
        b = b.TrimStart('0');
        return a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
    }

    public bool Equals(SemVer? other) => other is not null && CompareTo(other) == 0;
    public override bool Equals(object? obj) => Equals(obj as SemVer);
    public override int GetHashCode() => HashCode.Combine(Major, Minor, Patch, PreRelease);
    public override string ToString() => $"{Major}.{Minor}.{Patch}{(IsPreRelease ? "-" + PreRelease : "")}";

    public static bool operator <(SemVer a, SemVer b) => a.CompareTo(b) < 0;
    public static bool operator >(SemVer a, SemVer b) => a.CompareTo(b) > 0;
    public static bool operator <=(SemVer a, SemVer b) => a.CompareTo(b) <= 0;
    public static bool operator >=(SemVer a, SemVer b) => a.CompareTo(b) >= 0;
}
