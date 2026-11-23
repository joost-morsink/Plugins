using AwesomeAssertions;

namespace BitWizards.Licensing.Test;

[TestClass]
public class VersionTests
{
    [TestMethod]
    [DataRow("1.0.0-preview", "1.0.0")]
    [DataRow("1.0.0-alpha", "1.0.0-alpha.1")]
    [DataRow("1.0.0-alpha.1", "1.0.0-alpha.beta")]
    [DataRow("1.0.0-alpha.beta", "1.0.0-beta")]
    [DataRow("1.0.0-beta.2", "1.0.0-beta.11")]
    [DataRow("1.0.0-rc.1", "1.0.0")]
    [DataRow("0.9.9", "1.0.0-preview")]
    public void Semver_precedence(string lower, string higher)
    {
        SemVer.Parse(lower).Should().BeLessThan(SemVer.Parse(higher));
        SemVer.Parse(higher).Should().BeGreaterThan(SemVer.Parse(lower));
    }

    [TestMethod]
    public void Build_metadata_does_not_count_and_short_versions_are_filled()
    {
        SemVer.Parse("1.2.3+abc").Should().Be(SemVer.Parse("1.2.3+def"));
        SemVer.Parse("1").Should().Be(SemVer.Parse("1.0.0"));
        SemVer.Parse("1.2").ToString().Should().Be("1.2.0");
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("x")]
    [DataRow("1.2.3.4")]
    [DataRow("1.-2")]
    [DataRow("1.0.0-")]
    [DataRow("1.0.0-a..b")]
    [DataRow("20261122201313.1")]
    public void Not_a_version(string text) => SemVer.TryParse(text, out _).Should().BeFalse();

    // the cases that decision 009 asks for: a pre-release is inside the range of the release it leads up to, and no NuGet rule leaves it out
    [TestMethod]
    [DataRow("0.1.0", true)]
    [DataRow("0.11.0", true)]
    [DataRow("0.11.0-preview.20261122201313", true)]
    [DataRow("0.1.0-preview", false)]
    [DataRow("1.0.0-preview", true)]
    [DataRow("1.0.0", false)]
    [DataRow("1.1.0-preview", false)]
    [DataRow("2.0.0-preview", false)]
    public void Range_0_1_0_to_1(string version, bool inside)
        => VersionRange.Parse("[0.1.0, 1)").Contains(SemVer.Parse(version)).Should().Be(inside);

    [TestMethod]
    public void Brackets_and_open_ends()
    {
        VersionRange.Parse("(1.0.0, 2.0.0]").Contains(SemVer.Parse("1.0.0")).Should().BeFalse();
        VersionRange.Parse("(1.0.0, 2.0.0]").Contains(SemVer.Parse("2.0.0")).Should().BeTrue();
        VersionRange.Parse("[1.0.0, )").Contains(SemVer.Parse("99.0.0")).Should().BeTrue();
        VersionRange.Parse("[, 1.0.0)").Contains(SemVer.Parse("0.0.1")).Should().BeTrue();
    }

    [TestMethod]
    [DataRow("1.0.0")]
    [DataRow("[1.0.0]x")]
    [DataRow("[1.0.0, 2.0.0, 3.0.0]")]
    [DataRow("[a, b)")]
    public void Not_a_range(string text) => VersionRange.TryParse(text, out _).Should().BeFalse();
}
