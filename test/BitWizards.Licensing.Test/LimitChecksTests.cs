using AwesomeAssertions;

namespace BitWizards.Licensing.Test;

[TestClass]
public class LimitChecksTests
{
    private static readonly TestLimits Free = Licence.Free.ReadLimits<TestLimits>().Value;

    [TestMethod]
    public void Count_takes_the_name_and_the_maximum_from_the_selected_property()
    {
        Free.Count(l => l.MaximumNumberOfPages, 50).Should().BeNull();
        var exceeded = Free.Count(l => l.MaximumNumberOfPages, 51)!;
        exceeded.Limit.Should().Be("MAXIMUM_NUMBER_OF_PAGES", "the JsonPropertyName is the name of the limit");
        exceeded.Message.Should().Contain("51 is over").And.Contain("at most 50").And.Contain("the free tier").And.Contain(LimitCheck.LicenceUrl);
        Free.Count(l => l.MaximumNumberOfTriples, 1001)!.Limit.Should().Be("MaximumNumberOfTriples");
    }

    [TestMethod]
    public void The_licence_the_limits_were_read_from_is_the_source_in_the_message()
    {
        var licence = new Licence(new LicenceStatus(LicenceKind.NoLicence, "", ""), "the licence of Acme", new() { ["MAXIMUM_NUMBER_OF_PAGES"] = 5 });
        var limits = licence.ReadLimits<TestLimits>().Value;
        limits.Licence.Should().BeSameAs(licence);
        limits.Count(l => l.MaximumNumberOfPages, 6)!.Message.Should().Contain("the licence of Acme allows at most 5");
    }

    [TestMethod]
    public void Null_is_unlimited()
    {
        var unlimited = new Licence(new LicenceStatus(LicenceKind.NoLicence, "", ""), "x", new() { ["MaximumNumberOfImports"] = null }).ReadLimits<TestLimits>().Value;
        unlimited.Count(l => l.MaximumNumberOfImports, long.MaxValue).Should().BeNull();
        Free.Count(l => l.MaximumNumberOfImports, 1).Should().NotBeNull();
    }

    [TestMethod]
    public void Enabled_and_OneOf_select_their_property()
    {
        Free.Enabled(l => l.Export)!.Limit.Should().Be("Export");
        Free.OneOf(l => l.ReportFormats, "JSON").Should().BeNull();
        Free.OneOf(l => l.ReportFormats, "junit")!.Message.Should().Contain("junit").And.Contain("json").And.Contain("ReportFormats");
        Free.Enabled(l => l.Export)!.Message.Should().Contain("Export").And.Contain("off");
    }

    [TestMethod]
    public void A_selector_that_is_not_a_property_is_refused()
    {
        var act = () => Free.Count(l => l.MaximumNumberOfPages + 1, 1);
        act.Should().Throw<ArgumentException>();
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static TestLimits Licensed(string? exp = null, string version = "0.11.0", string? until = null)
    {
        var issuer = new Issuer();
        var claims = new Dictionary<string, object?>
        {
            ["company"] = "Acme", ["products"] = new { ks = "[0.1.0, 1)" }, ["limits"] = new { MAXIMUM_NUMBER_OF_PAGES = 5000, export = true },
            ["exp"] = exp, ["prerelease_until"] = until
        }.Where(p => p.Value is not null).ToDictionary();
        var licence = LicenceValidator.Validate(issuer.Token(claims), "ks", version, new DateTimeOffset(2026, 11, 23, 0, 0, 0, TimeSpan.Zero), issuer.Keys);
        return licence.ReadLimits<TestLimits>().Value;
    }

    [TestMethod]
    public void The_limits_know_when_the_licence_ends_and_for_which_versions()
    {
        var limits = Licensed(exp: "2026-12-01");
        limits.Expires.Should().Be(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        limits.Versions!.ToString().Should().Be("[0.1.0, 1)");
        limits.Version.Should().Be(SemVer.Parse("0.11.0"));
        Free.Expires.Should().BeNull();
        Free.Versions.Should().BeNull();
    }

    [TestMethod]
    public void A_pre_release_ends_with_the_earlier_of_exp_and_prerelease_until()
    {
        Licensed(exp: "2027-01-01", version: "0.12.0-beta.1", until: "2026-12-01").Expires.Should().Be(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        Licensed(exp: "2026-12-01", version: "0.12.0-beta.1", until: "2027-01-01").Expires.Should().Be(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
    }

    [TestMethod]
    public void A_licence_that_has_expired_since_it_was_read_is_checked_as_the_free_tier()
    {
        var limits = Licensed(exp: "2026-12-01");
        limits.Clock = new FixedClock(new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero));
        limits.Count(l => l.MaximumNumberOfPages, 100).Should().BeNull("the licence holds: 5000");
        limits.Enabled(l => l.Export).Should().BeNull();

        limits.Clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero));
        var exceeded = limits.Count(l => l.MaximumNumberOfPages, 100)!;
        exceeded.Message.Should().StartWith("Checked as the free tier, because the licence of Acme expired on 2026-12-01:").And.Contain("at most 50");
        limits.Enabled(l => l.Export)!.Message.Should().Contain("expired").And.Contain("off");
        limits.OneOf(l => l.ReportFormats, "junit")!.Message.Should().Contain("expired");
        limits.MaximumNumberOfPages.Should().Be(5000, "the limits themselves are not changed: the licence may be read again");
    }

    [TestMethod]
    public void A_version_outside_the_range_is_checked_as_the_free_tier()
    {
        var limits = Licensed();
        limits.Count(l => l.MaximumNumberOfPages, 100).Should().BeNull();
        limits.Version = SemVer.Parse("1.2.0");
        limits.Count(l => l.MaximumNumberOfPages, 100)!.Message.Should().Contain("ks 1.2.0 is outside the range [0.1.0, 1)").And.Contain("Checked as the free tier").And.Contain("at most 50");
    }

    [TestMethod]
    public void An_expiry_date_that_has_passed_when_reading_is_the_free_tier()
    {
        var issuer = new Issuer();
        var licence = LicenceValidator.Validate(issuer.Token(new { company = "Acme", products = new { ks = "[0.1.0, 1)" }, exp = "2026-01-01" }), "ks", "0.11.0",
            new DateTimeOffset(2026, 11, 23, 0, 0, 0, TimeSpan.Zero), issuer.Keys);
        licence.Status.Kind.Should().Be(LicenceKind.Expired);
        licence.Status.Problem.Should().Contain("expired on 2026-01-01");
        licence.Source.Should().Be(Licence.FreeTierName);
    }

    [TestMethod]
    public void A_perpetual_version_is_still_checked_against_the_licence_after_the_expiry()
    {
        var issuer = new Issuer();
        var now = new DateTimeOffset(2026, 11, 23, 0, 0, 0, TimeSpan.Zero);
        var token = issuer.Token(new { company = "Acme", products = new { ks = "[0.1.0, 1)" }, perpetual = new { ks = "[0.1.0, 0.5)" }, exp = "2026-12-01", limits = new { export = true } });
        var limits = LicenceValidator.Validate(token, "ks", "0.4.0", now, issuer.Keys).ReadLimits<TestLimits>().Value;
        var later = now.AddYears(5);
        limits.Problem(later).Should().BeNull();
        // a part with a version of its own, which only the range with an end covers
        limits.Version = SemVer.TryParse("0.11.0", out var part) ? part : null;
        limits.Problem(now).Should().BeNull();
        limits.Problem(later).Should().Contain("expired on 2026-12-01");
    }
}
