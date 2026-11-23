using AwesomeAssertions;

namespace BitWizards.Licensing.Test;

[TestClass]
public class LimitTests
{
    [TestMethod]
    public void Free_tier_is_the_default_and_needs_no_setup()
    {
        var free = Entitlements.Free;
        free.Source.Should().Be("the free tier");
        free.Pages.Maximum.Should().Be(50);
        free.Triples.Maximum.Should().Be(1000);
        free.Imports.Maximum.Should().Be(0);
        free.Export.Enabled.Should().BeFalse();
        free.ReportFormats.Allowed.Should().Equal("json");
        free.All.Select(l => l.Name).Should().Equal(
            "MAXIMUM_NUMBER_OF_PAGES", "MAXIMUM_NUMBER_OF_TRIPLES", "MAXIMUM_NUMBER_OF_IMPORTS", "MAXIMUM_NUMBER_OF_ASSEMBLIES",
            "ENABLED_REPORT_FORMATS", "EXPORT_ENABLED", "REVSPEC_ABILITIES");
    }

    [TestMethod]
    public void A_count_over_the_limit_names_the_constant_the_number_and_how_to_get_a_licence()
    {
        Entitlements.Free.Pages.Check(50).Should().BeNull();
        var exceeded = Entitlements.Free.Pages.Check(51)!;
        exceeded.Limit.Should().Be("MAXIMUM_NUMBER_OF_PAGES");
        exceeded.Message.Should().Contain("51 pages").And.Contain("at most 50").And.Contain("MAXIMUM_NUMBER_OF_PAGES").And.Contain("licence");
        var act = () => Entitlements.Free.Pages.Require(51);
        act.Should().Throw<LimitExceededException>().Which.Exceeded.Limit.Should().Be("MAXIMUM_NUMBER_OF_PAGES");
    }

    [TestMethod]
    public void Zero_imports_means_no_federation()
    {
        Entitlements.Free.Imports.Check(0).Should().BeNull();
        Entitlements.Free.Imports.Check(1).Should().NotBeNull();
    }

    [TestMethod]
    public void A_feature_that_is_off_says_so()
    {
        Entitlements.Free.Export.Check()!.Message.Should().Contain("export").And.Contain("EXPORT_ENABLED");
        Entitlements.Free.ReportFormats.Check("json").Should().BeNull();
        Entitlements.Free.ReportFormats.Check("JSON").Should().BeNull();
        Entitlements.Free.ReportFormats.Check("junit")!.Message.Should().Contain("junit").And.Contain("json");
        Entitlements.Free.Revisions.Check("tag").Should().NotBeNull();
    }
}
