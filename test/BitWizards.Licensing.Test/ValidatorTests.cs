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
        licence.Entitlements.Source.Should().Be("the licence of Acme");
    }

    [TestMethod]
    public void The_limits_of_the_token_replace_the_free_tier_and_the_rest_stays_free()
    {
        var licence = Check(_issuer.Token(Claims(limits: new Dictionary<string, object?>
        {
            ["MAXIMUM_NUMBER_OF_PAGES"] = 5000, ["MAXIMUM_NUMBER_OF_IMPORTS"] = null, ["EXPORT_ENABLED"] = true,
            ["ENABLED_REPORT_FORMATS"] = new[] { "json", "junit", "ttl" }
        })));
        var e = licence.Entitlements;
        e.Pages.Maximum.Should().Be(5000);
        e.Export.Enabled.Should().BeTrue();
        e.ReportFormats.Allowed.Should().Equal("json", "junit", "ttl");
        e.Triples.Maximum.Should().Be(1000, "a limit that the token does not name stays at the free tier");
        e.Assemblies.Maximum.Should().Be(10);
    }

    [TestMethod]
    public void Null_is_unlimited()
    {
        var e = Check(_issuer.Token(Claims(limits: new Dictionary<string, object?> { ["MAXIMUM_NUMBER_OF_PAGES"] = null }))).Entitlements;
        e.Pages.Maximum.Should().BeNull();
        e.Pages.Check(long.MaxValue).Should().BeNull();
    }

    [TestMethod]
    public void A_limit_for_one_product_only()
    {
        var claims = Claims(limits: new { MAXIMUM_NUMBER_OF_PAGES = 100 }, productLimits: new { giki = new { MAXIMUM_NUMBER_OF_PAGES = 9000 } });
        Check(_issuer.Token(claims), product: "ks").Entitlements.Pages.Maximum.Should().Be(100);
        Check(_issuer.Token(claims), product: "giki").Entitlements.Pages.Maximum.Should().Be(9000);
    }

    [TestMethod]
    public void An_unknown_limit_or_a_value_that_does_not_fit_is_a_note_and_not_a_failure()
    {
        var licence = Check(_issuer.Token(Claims(limits: new Dictionary<string, object?>
        {
            ["MAXIMUM_NUMBER_OF_HOLOGRAMS"] = 3, ["MAXIMUM_NUMBER_OF_PAGES"] = "many", ["MAXIMUM_NUMBER_OF_TRIPLES"] = 7
        })));
        licence.Status.IsLicensed.Should().BeTrue();
        licence.Status.Notes.Should().HaveCount(2);
        licence.Entitlements.Triples.Maximum.Should().Be(7);
        licence.Entitlements.Pages.Maximum.Should().Be(50);
        licence.Status.StartupLines.Should().HaveCount(2);
    }

    [TestMethod]
    public void A_product_that_the_licence_does_not_name_is_the_free_tier()
    {
        var licence = Check(_issuer.Token(Claims()), product: "asma");
        licence.Status.Kind.Should().Be(LicenceKind.ProductNotLicensed);
        licence.Entitlements.Should().BeSameAs(Entitlements.Free);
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
            licence.Entitlements.Should().BeSameAs(Entitlements.Free);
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
        licence.Entitlements.Should().BeSameAs(Entitlements.Free);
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
    public void A_licence_without_company_or_products_is_invalid()
    {
        Check(_issuer.Token(new { products = new { ks = "[0.1.0, 1)" } })).Status.Kind.Should().Be(LicenceKind.Invalid);
        Check(_issuer.Token(new { company = "Acme" })).Status.Kind.Should().Be(LicenceKind.Invalid);
        Check(_issuer.Token(Claims(range: "soon"))).Status.Problem.Should().Contain("not a version range");
    }

    [TestMethod]
    public void The_embedded_keys_have_no_production_key_yet()
        => Check(_issuer.Token(Claims()), keys: LicenceKeys.Embedded).Status.Problem.Should().Contain("not known");
}
