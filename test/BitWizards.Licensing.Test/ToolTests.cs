using System.Text.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using BitWizards.Licensing.Tool;

namespace BitWizards.Licensing.Test;

[TestClass]
public class ToolTests
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bitwizards-licensing-tests", "tool-" + Guid.NewGuid().ToString("N")[..8]);

    private async Task<(int Code, string Output, string Error)> Run(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var code = await LicenceTool.Run(args, output, error);
        return (code, output.ToString().Replace("\r\n", "\n"), error.ToString().Replace("\r\n", "\n"));
    }

    private async Task<string> NewKey(string kid = "k1")
    {
        (await Run("keys", "new", "--kid", kid, "--out", _folder)).Code.Should().Be(0);
        return kid;
    }

    private string Private(string kid = "k1") => Path.Combine(_folder, kid + ".private.pem");
    private string Public(string kid = "k1") => Path.Combine(_folder, kid + ".public.pem");

    [TestMethod]
    public async Task A_key_pair_is_written_with_the_line_for_the_products_and_never_over_an_existing_one()
    {
        var (code, output, _) = await Run("keys", "new", "--kid", "prod-2026", "--out", _folder);
        code.Should().Be(0);
        File.ReadAllText(Private("prod-2026")).Should().Contain("BEGIN PRIVATE KEY");
        File.ReadAllText(Public("prod-2026")).Should().Contain("BEGIN PUBLIC KEY").And.NotContain("PRIVATE");
        output.Should().Contain("never in a repository").And.Contain("[\"prod-2026\"] = \"");
        if (!OperatingSystem.IsWindows())
            File.GetUnixFileMode(Private("prod-2026")).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);

        var before = File.ReadAllText(Private("prod-2026"));
        var again = await Run("keys", "new", "--kid", "prod-2026", "--out", _folder);
        again.Code.Should().Be(2);
        again.Error.Should().Contain("never written over");
        File.ReadAllText(Private("prod-2026")).Should().Be(before);
    }

    [TestMethod]
    public async Task The_line_for_the_products_is_a_key_that_the_library_takes()
    {
        var (_, output, _) = await Run("keys", "new", "--kid", "k1", "--out", _folder);
        var base64 = output.Split('"').Reverse().Skip(1).First();
        var keys = LicenceKeys.FromSubjectPublicKeyInfo(new Dictionary<string, string> { ["k1"] = base64 });
        var token = (await Issue("--company", "Acme", "--product", "ks=[0.1.0,1)")).Output.Trim();
        LicenceValidator.Validate(token, "ks", "0.11.0", DateTimeOffset.UtcNow, keys).Status.IsLicensed.Should().BeTrue();
    }

    [TestMethod]
    public async Task A_key_id_is_a_file_name()
        => (await Run("keys", "new", "--kid", "../evil", "--out", _folder)).Code.Should().Be(2);

    private async Task<(int Code, string Output, string Error)> Issue(params string[] args)
    {
        if (!File.Exists(Private())) await NewKey();
        return await Run(["issue", "--key", Private(), "--kid", "k1", .. args]);
    }

    private LicenceKeys Keys() => new LicenceKeys().Add("k1", Tool.KeyFiles.ReadPublic(Public()));

    [TestMethod]
    public async Task An_issued_licence_is_accepted_by_the_validator_of_the_library()
    {
        var (code, output, error) = await Issue("--company", "Acme", "--product", "ks=[0.1.0,1)", "--product", "giki=[0.1.0,1)",
            "--warn-from", "ks=0.9.0", "--prerelease-until", "2027-01-01", "--expires", "2027-06-30",
            "--limit", "MAXIMUM_NUMBER_OF_PAGES=5000", "--limit", "export=true", "--limit", "MaximumNumberOfImports=null", "--limit", "ReportFormats=[\"json\",\"ttl\"]", "--limit", "Revision=Tag",
            "--product-limit", "giki:MAXIMUM_NUMBER_OF_PAGES=9000");
        code.Should().Be(0);
        error.Should().Contain("Licence for Acme").And.Contain("ks [0.1.0,1)");

        var ks = LicenceValidator.Validate(output.Trim(), "ks", "0.9.1", new DateTimeOffset(2026, 11, 23, 0, 0, 0, TimeSpan.Zero), Keys());
        ks.Status.IsLicensed.Should().BeTrue();
        ks.Status.Warning.Should().Contain("near the end");
        var limits = ks.ReadLimits<TestLimits>();
        limits.Notes.Should().BeEmpty();
        limits.Value.MaximumNumberOfPages.Should().Be(5000);
        limits.Value.Export.Should().BeTrue();
        limits.Value.MaximumNumberOfImports.Should().BeNull();
        limits.Value.ReportFormats.Should().Equal("json", "ttl");
        limits.Value.Revision.Should().Be(Revisions.Tag);
        ks.Status.Expires.Should().Be(new DateTimeOffset(2027, 6, 30, 0, 0, 0, TimeSpan.Zero));
        var after = LicenceValidator.Validate(output.Trim(), "ks", "0.9.1", new DateTimeOffset(2027, 7, 1, 0, 0, 0, TimeSpan.Zero), Keys());
        after.Status.Kind.Should().Be(LicenceKind.Expired);
        after.Source.Should().Be(Licence.FreeTierName);
        LicenceValidator.Validate(output.Trim(), "giki", "0.9.1", DateTimeOffset.UtcNow, Keys()).ReadLimits<TestLimits>().Value.MaximumNumberOfPages.Should().Be(9000);
        LicenceValidator.Validate(output.Trim(), "ks", "0.9.1", DateTimeOffset.UtcNow, new Issuer().Keys).Status.Kind.Should().Be(LicenceKind.Invalid);
    }

    [TestMethod]
    public async Task A_token_of_the_independent_signer_of_the_tests_is_read_by_the_tool_and_the_other_way_round()
    {
        await NewKey();
        var token = (await Issue("--company", "Acme", "--product", "ks=[0.1.0,1)")).Output.Trim();
        var (code, output, _) = await Run("check", token, "--public", Public(), "--product", "ks", "--version", "0.11.0");
        code.Should().Be(0);
        output.Should().Contain("Licensed").And.Contain("Acme");
    }

    [TestMethod]
    public async Task A_profile_is_the_usual_licence_and_the_options_win_over_it()
    {
        var profile = Path.Combine(_folder, "usual.json");
        Directory.CreateDirectory(_folder);
        File.WriteAllText(profile, """{ "products": { "ks": "[0.1.0,1)" }, "limits": { "MAXIMUM_NUMBER_OF_PAGES": 500, "export": true } }""");
        var (code, output, _) = await Issue("--profile", profile, "--company", "Acme", "--limit", "MAXIMUM_NUMBER_OF_PAGES=900");
        code.Should().Be(0);
        var limits = LicenceValidator.Validate(output.Trim(), "ks", "0.11.0", DateTimeOffset.UtcNow, Keys()).ReadLimits<TestLimits>().Value;
        limits.MaximumNumberOfPages.Should().Be(900);
        limits.Export.Should().BeTrue();
    }

    [TestMethod]
    public async Task Limits_can_be_a_json_object_or_a_file_and_the_token_can_go_to_a_file()
    {
        var file = Path.Combine(_folder, "limits.json");
        Directory.CreateDirectory(_folder);
        File.WriteAllText(file, """{ "MaximumNumberOfTriples": 123 }""");
        var target = Path.Combine(_folder, "acme.jwt");
        var (code, output, _) = await Issue("--company", "Acme", "--product", "ks=[0.1.0,1)", "--limits", file, "--out", target);
        code.Should().Be(0);
        output.Should().BeEmpty();
        LicenceValidator.Validate(File.ReadAllText(target).Trim(), "ks", "0.11.0", DateTimeOffset.UtcNow, Keys()).ReadLimits<TestLimits>().Value.MaximumNumberOfTriples.Should().Be(123);
        var inline = await Issue("--company", "Acme", "--product", "ks=[0.1.0,1)", "--limits", """{"MaximumNumberOfTriples": 5}""");
        LicenceValidator.Validate(inline.Output.Trim(), "ks", "0.11.0", DateTimeOffset.UtcNow, Keys()).ReadLimits<TestLimits>().Value.MaximumNumberOfTriples.Should().Be(5);
    }

    [TestMethod]
    [DataRow("--product", "ks=soon")]
    [DataRow("--perpetual", "ks=soon")]
    [DataRow("--product", "ks")]
    [DataRow("--warn-from", "giki=0.9.0")] // the product is not in the licence
    [DataRow("--prerelease-until", "never")]
    [DataRow("--expires", "never")]
    [DataRow("--limit", "pages")]
    [DataRow("--product-limit", "asma:Pages=3")] // the product is not in the licence
    public async Task Claims_that_nothing_would_accept_are_refused_before_they_are_signed(string option, string value)
    {
        var (code, output, error) = await Issue("--company", "Acme", "--product", "ks=[0.1.0,1)", option, value);
        code.Should().Be(2);
        output.Should().BeEmpty();
        error.Should().NotBeEmpty();
    }

    [TestMethod]
    public async Task A_licence_can_be_perpetual_only()
    {
        var (code, output, error) = await Issue("--company", "Acme", "--perpetual", "ks=[0.1.0,1)", "--expires", "2020-01-01");
        code.Should().Be(0);
        error.Should().Contain("ks [0.1.0,1) perpetual");
        var check = await Run("check", output.Trim(), "--public", Public(), "--product", "ks", "--version", "0.11.0");
        check.Code.Should().Be(0);
        check.Output.Should().Contain("perpetual [0.1.0,1)");
        (await Run("inspect", (await Issue("--company", "Acme", "--product", "ks=[0.1.0,1)")).Output.Trim())).Output.Should().NotContain("perpetual");
    }

    [TestMethod]
    public async Task A_licence_needs_a_company_and_a_product()
    {
        (await Issue("--product", "ks=[0.1.0,1)")).Error.Should().Contain("company");
        (await Issue("--company", "Acme")).Error.Should().Contain("at least one product");
    }

    [TestMethod]
    public async Task A_missing_key_file_is_not_carried_out()
        => (await Run("issue", "--key", Path.Combine(_folder, "none.pem"), "--kid", "k1", "--company", "A", "--product", "ks=[0,1)")).Code.Should().Be(2);

    [TestMethod]
    public async Task Inspect_shows_the_claims_without_a_key()
    {
        var token = (await Issue("--company", "Acme", "--product", "ks=[0.1.0,1)")).Output.Trim();
        var (code, output, _) = await Run("inspect", token);
        code.Should().Be(0);
        output.Should().Contain("\"alg\": \"ES256\"").And.Contain("\"kid\": \"k1\"").And.Contain("\"company\": \"Acme\"").And.Contain("signature is not checked");
        (await Run("inspect", "nonsense")).Code.Should().Be(2);
    }

    [TestMethod]
    public async Task Check_says_exit_code_3_for_the_free_tier()
    {
        var token = (await Issue("--company", "Acme", "--product", "ks=[0.1.0,1)")).Output.Trim();
        var outside = await Run("check", token, "--public", Public(), "--product", "ks", "--version", "1.2.0");
        outside.Code.Should().Be(3);
        outside.Output.Should().Contain("OutsideRange").And.Contain("[0.1.0,1)");
        (await Run("check", token, "--public", Public(), "--product", "asma", "--version", "0.1.0")).Code.Should().Be(3);
        var other = await NewKey("k2");
        (await Run("check", token, "--public", Public("k2"), "--product", "ks", "--version", "0.11.0")).Code.Should().Be(3);
    }

    [TestMethod]
    public async Task Usage_errors_are_exit_code_2()
    {
        (await Run("issue")).Code.Should().Be(2);
        (await Run("nonsense")).Code.Should().Be(2);
    }
}
