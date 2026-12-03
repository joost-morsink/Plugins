using System.Security.Cryptography;
using AwesomeAssertions;

namespace BitWizards.Licensing.Test;

[TestClass]
public class ValidatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 0, 0, 0, TimeSpan.Zero);
    private readonly Issuer _issuer = new();

    private object Claims(object? limits = null, object? warnFrom = null, string? until = null, object? productLimits = null, string range = "[0.1.0, 1)")
        => new Dictionary<string, object?>
        {
            ["company"] = "Acme", ["products"] = new { ks = range, giki = range }, ["limits"] = limits, ["warn_from"] = warnFrom,
            ["prerelease_until"] = until, ["product_limits"] = productLimits
        }.Where(p => p.Value is not null).ToDictionary();

    private static TestLimits Limits(Licence licence) => licence.ReadLimits<TestLimits>().Value;

    private Licence Check(string token, string version = "0.11.0", string product = "ks", LicenceKeys? keys = null)
        => LicenceValidator.Validate(token, product, version, Now, keys ?? _issuer.Keys);

    [TestMethod]
    public void A_valid_licence_inside_the_range_is_licensed()
    {
        var licence = Check(_issuer.Token(Claims()));
        licence.Status.Kind.Should().Be(LicenceKind.Licensed);
        licence.Status.Company.Should().Be("Acme");
        licence.Status.Range.Should().Be("[0.1.0, 1)");
        licence.Status.StartupLines.Should().BeEmpty();
        licence.Source.Should().Be("the licence of Acme");
    }

    [TestMethod]
    public void The_limits_of_the_token_replace_the_defaults_of_the_class_and_the_rest_stays()
    {
        var licence = Check(_issuer.Token(Claims(limits: new Dictionary<string, object?>
        {
            ["MAXIMUM_NUMBER_OF_PAGES"] = 5000, ["maximumNumberOfImports"] = null, ["export"] = true, ["ReportFormats"] = new[] { "json", "junit", "ttl" },
            ["Revision"] = "Tag"
        })));
        var limits = licence.ReadLimits<TestLimits>();
        limits.Notes.Should().BeEmpty();
        limits.Value.MaximumNumberOfPages.Should().Be(5000);
        limits.Value.MaximumNumberOfImports.Should().BeNull("null is unlimited");
        limits.Value.Export.Should().BeTrue();
        limits.Value.ReportFormats.Should().Equal("json", "junit", "ttl");
        limits.Value.Revision.Should().Be(Revisions.Tag);
        limits.Value.MaximumNumberOfTriples.Should().Be(1000, "a limit that the token does not name stays what the class has");
    }

    [TestMethod]
    public void Another_product_has_another_class_over_the_same_token()
    {
        var licence = Check(_issuer.Token(Claims(limits: new { maximumPages = 3, Pages = 7 })));
        // the limits are the token's own words: each product reads what it has a property for, and the rest is a note
        licence.Limits.Select(l => l.Key).Should().BeEquivalentTo("maximumPages", "Pages");
        var other = licence.ReadLimits<OtherLimits>();
        other.Value.Pages.Should().Be(7);
        other.Notes.Should().ContainSingle().Which.Should().Contain("maximumPages");
    }

    private sealed class OtherLimits : ProductLimits
    {
        public int Pages { get; init; } = 1;
    }

    [TestMethod]
    public void The_free_tier_is_the_defaults_of_the_class()
    {
        var licence = Check(_issuer.Token(Claims()), product: "asma");
        licence.Limits.Should().BeEmpty();
        licence.ReadLimits<TestLimits>().Value.MaximumNumberOfPages.Should().Be(50);
        Licence.Free.ReadLimits<TestLimits>().Value.Export.Should().BeFalse();
        Licence.Free.Source.Should().Be("the free tier");
    }

    [TestMethod]
    public void A_limit_for_one_product_only_is_on_top_of_the_shared_ones()
    {
        var claims = Claims(limits: new { MAXIMUM_NUMBER_OF_PAGES = 100, export = true }, productLimits: new { giki = new { MAXIMUM_NUMBER_OF_PAGES = 9000 } });
        Limits(Check(_issuer.Token(claims), product: "ks")).MaximumNumberOfPages.Should().Be(100);
        var giki = Limits(Check(_issuer.Token(claims), product: "giki"));
        giki.MaximumNumberOfPages.Should().Be(9000);
        giki.Export.Should().BeTrue();
    }

    [TestMethod]
    public void An_unknown_limit_or_a_value_that_does_not_fit_is_a_note_and_not_a_failure()
    {
        var licence = Check(_issuer.Token(Claims(limits: new Dictionary<string, object?>
        {
            ["MAXIMUM_NUMBER_OF_HOLOGRAMS"] = 3, ["MAXIMUM_NUMBER_OF_PAGES"] = "many", ["MaximumNumberOfTriples"] = 7, ["Revision"] = "Hologram", ["NotALimit"] = "x"
        })));
        licence.Status.IsLicensed.Should().BeTrue();
        var limits = licence.ReadLimits<TestLimits>();
        limits.Notes.Should().HaveCount(4);
        limits.Notes.Should().Contain(n => n.Contains("HOLOGRAMS")).And.Contain(n => n.Contains("MAXIMUM_NUMBER_OF_PAGES")).And.Contain(n => n.Contains("Revision")).And.Contain(n => n.Contains("NotALimit"));
        limits.Value.MaximumNumberOfTriples.Should().Be(7, "the limits that fit still apply");
        limits.Value.MaximumNumberOfPages.Should().Be(50);
        limits.Value.Revision.Should().Be(Revisions.Branch);
    }

    [TestMethod]
    public void A_product_that_the_licence_does_not_name_is_the_free_tier()
    {
        var licence = Check(_issuer.Token(Claims()), product: "asma");
        licence.Status.Kind.Should().Be(LicenceKind.ProductNotLicensed);
        licence.Source.Should().Be("the free tier");
            licence.Limits.Should().BeEmpty();
    }

    // decision 009: pre-releases count as licensed; the release and later versions do not
    [TestMethod]
    [DataRow("0.11.0", LicenceKind.Licensed)]
    [DataRow("0.11.0-preview.20261122201313", LicenceKind.Licensed)]
    [DataRow("1.0.0-preview", LicenceKind.Licensed)]
    [DataRow("1.0.0", LicenceKind.OutsideRange)]
    [DataRow("1.1.0-preview", LicenceKind.OutsideRange)]
    [DataRow("2.0.0-preview", LicenceKind.OutsideRange)]
    public void The_range_in_semver_order(string version, LicenceKind kind)
    {
        var licence = Check(_issuer.Token(Claims()), version);
        licence.Status.Kind.Should().Be(kind);
        if (kind != LicenceKind.Licensed)
        {
            licence.Source.Should().Be("the free tier");
            licence.Limits.Should().BeEmpty();
            licence.Status.Problem.Should().Contain(version).And.Contain("[0.1.0, 1)").And.Contain("Acme");
        }
    }

    [TestMethod]
    public void A_pre_release_of_the_next_major_warns_but_works()
    {
        var licence = Check(_issuer.Token(Claims()), "1.0.0-preview");
        licence.Status.IsLicensed.Should().BeTrue();
        licence.Status.Warning.Should().Contain("1.0.0-preview").And.Contain("needs a new licence");
        Check(_issuer.Token(Claims()), "0.11.0-preview.1").Status.Warning.Should().BeNull();
    }

    [TestMethod]
    public void The_warning_starts_at_the_version_of_the_claim()
    {
        var token = _issuer.Token(Claims(warnFrom: new { ks = "0.9.0" }));
        Check(token, "0.8.9").Status.Warning.Should().BeNull();
        Check(token, "0.9.0").Status.Warning.Should().Contain("near the end").And.Contain("[0.1.0, 1)");
        Check(token, "0.9.0").Status.IsLicensed.Should().BeTrue();
    }

    [TestMethod]
    public void The_pre_release_expiry_applies_to_pre_releases_only()
    {
        var token = _issuer.Token(Claims(until: "2026-11-01"));
        Check(token, "0.11.0-preview.1").Status.Kind.Should().Be(LicenceKind.PreReleaseExpired);
        Check(token, "0.11.0").Status.Kind.Should().Be(LicenceKind.Licensed);
        Check(_issuer.Token(Claims(until: "2027-01-01")), "0.11.0-preview.1").Status.Kind.Should().Be(LicenceKind.Licensed);
        Check(_issuer.Token(Claims(until: "2027-01-01")), "0.11.0-preview.1").Status.Kind.Should().Be(LicenceKind.Licensed);
    }

    [TestMethod]
    public void A_version_that_is_not_semver_is_the_free_tier_and_does_not_throw()
    {
        var licence = Check(_issuer.Token(Claims()), "20261122.1.0.5");
        licence.Status.Kind.Should().Be(LicenceKind.Invalid);
        licence.Status.Problem.Should().Contain("not a semantic version");
    }

    [TestMethod]
    public void A_signature_of_another_key_is_invalid()
    {
        var token = new Issuer().Token(Claims()); // same kid, another key
        var licence = Check(token);
        licence.Status.Kind.Should().Be(LicenceKind.Invalid);
        licence.Status.Problem.Should().Contain("signature");
        licence.Source.Should().Be("the free tier");
            licence.Limits.Should().BeEmpty();
    }

    [TestMethod]
    public void A_changed_payload_is_invalid()
    {
        var parts = _issuer.Token(Claims()).Split('.');
        var other = _issuer.Token(Claims(limits: new { MAXIMUM_NUMBER_OF_PAGES = 1 })).Split('.');
        Check(parts[0] + "." + other[1] + "." + parts[2]).Status.Kind.Should().Be(LicenceKind.Invalid);
    }

    [TestMethod]
    public void An_unknown_key_id_is_invalid_and_a_second_key_makes_a_rotation()
    {
        var old = new Issuer("old");
        var token = old.Token(Claims());
        Check(token).Status.Problem.Should().Contain("'old'");
        Check(token, keys: _issuer.Keys.Add("old", old.Key)).Status.IsLicensed.Should().BeTrue();
    }

    [TestMethod]
    [DataRow("none")]
    [DataRow("HS256")]
    public void Other_algorithms_are_refused(string alg)
        => Check(_issuer.Token(Claims(), alg)).Status.Problem.Should().Contain("ES256");

    [TestMethod]
    public void A_token_without_a_key_id_is_refused()
        => Check(_issuer.Token(Claims(), kid: null)).Status.Problem.Should().Contain("names no key");

    [TestMethod]
    [DataRow("")]
    [DataRow("abc")]
    [DataRow("a.b.c")]
    [DataRow("!!.!!.!!")]
    [DataRow("eyJhbGciOiJFUzI1NiJ9.e30.AAAA")]
    public void Garbage_is_invalid_and_does_not_throw(string token)
        => Check(token).Status.Kind.Should().Be(LicenceKind.Invalid);

    [TestMethod]
    public void A_perpetual_range_needs_no_other_range_and_does_not_end()
    {
        var licence = Check(_issuer.Token(new { company = "Acme", perpetual = new { ks = "[0.1.0, 1)" }, exp = "2026-01-01" }));
        licence.Status.IsLicensed.Should().BeTrue();
        licence.Status.Expires.Should().BeNull();
        licence.Status.Range.Should().BeNull();
        licence.Status.Perpetual.Should().Be("[0.1.0, 1)");
    }

    [TestMethod]
    [DataRow("0.4.0", LicenceKind.Licensed)]
    [DataRow("0.11.0", LicenceKind.Expired)]
    [DataRow("1.0.0", LicenceKind.OutsideRange)]
    public void After_the_expiry_only_the_perpetual_range_is_licensed(string version, LicenceKind kind)
        => Check(_issuer.Token(new { company = "Acme", products = new { ks = "[0.1.0, 1)" }, perpetual = new { ks = "[0.1.0, 0.5)" }, exp = "2026-01-01" }), version)
            .Status.Kind.Should().Be(kind);

    [TestMethod]
    public void A_pre_release_warns_when_its_release_is_only_covered_by_a_range_that_has_expired()
    {
        var token = _issuer.Token(new { company = "Acme", products = new { ks = "[0.1.0, 1)" }, perpetual = new { ks = "[0.1.0, 0.5)" }, exp = "2026-01-01" });
        var licence = Check(token, "0.5.0-preview");
        licence.Status.IsLicensed.Should().BeTrue();
        licence.Status.Warning.Should().Contain("needs a new licence");
        Check(token, "0.4.0-preview").Status.Warning.Should().BeNull();
    }

    [TestMethod]
    public void A_perpetual_claim_that_is_null_is_no_perpetual_licence()
    {
        var licence = Check(_issuer.Token(new { company = "Acme", products = new { ks = "[0.1.0, 1)" }, perpetual = (object?)null, exp = "2026-01-01" }));
        licence.Status.Kind.Should().Be(LicenceKind.Expired);
        licence.Status.Perpetual.Should().BeNull();
    }

    [TestMethod]
    public void A_licence_without_a_company_is_invalid_and_without_ranges_covers_nothing()
    {
        Check(_issuer.Token(new { products = new { ks = "[0.1.0, 1)" } })).Status.Kind.Should().Be(LicenceKind.Invalid);
        Check(_issuer.Token(new { company = "Acme" })).Status.Kind.Should().Be(LicenceKind.ProductNotLicensed);
        Check(_issuer.Token(Claims(range: "soon"))).Status.Problem.Should().Contain("not a version range");
    }

    [TestMethod]
    public void Without_keys_of_the_product_no_token_is_valid()
        => Check(_issuer.Token(Claims()), keys: new LicenceKeys()).Status.Problem.Should().Contain("not known");
}
