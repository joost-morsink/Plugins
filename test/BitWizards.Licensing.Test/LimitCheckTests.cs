using AwesomeAssertions;

namespace BitWizards.Licensing.Test;

[TestClass]
public class LimitCheckTests
{
    private static readonly Licence Free = Licence.Free;

    [TestMethod]
    public void A_count_over_the_maximum_names_the_limit_the_number_and_how_to_get_a_licence()
    {
        LimitCheck.Count(Free, "MAXIMUM_NUMBER_OF_PAGES", 50, 50).Should().BeNull();
        var exceeded = LimitCheck.Count(Free, "MAXIMUM_NUMBER_OF_PAGES", 51, 50)!;
        exceeded.Limit.Should().Be("MAXIMUM_NUMBER_OF_PAGES");
        exceeded.Message.Should().Contain("51 is over").And.Contain("the free tier allows at most 50").And.Contain("MAXIMUM_NUMBER_OF_PAGES").And.Contain("licence");
        var act = () => exceeded.OrThrow();
        act.Should().Throw<LimitExceededException>().Which.Exceeded.Should().Be(exceeded);
    }

    [TestMethod]
    public void Null_is_unlimited_and_zero_is_none()
    {
        LimitCheck.Count(Free, "X", long.MaxValue, null).Should().BeNull();
        LimitCheck.Count(Free, "IMPORTS", 0, 0).Should().BeNull();
        LimitCheck.Count(Free, "IMPORTS", 1, 0).Should().NotBeNull();
    }

    [TestMethod]
    public void The_message_names_who_allows_it()
    {
        var licence = new Licence(new LicenceStatus(LicenceKind.Licensed, "ks", "0.11.0"), "the licence of Acme", []);
        LimitCheck.Count(licence, "X", 2, 1)!.Message.Should().Contain("the licence of Acme allows at most 1");
    }

    [TestMethod]
    public void A_feature_that_is_off_says_so()
    {
        LimitCheck.Enabled(Free, "EXPORT_ENABLED", true).Should().BeNull();
        LimitCheck.Enabled(Free, "EXPORT_ENABLED", false)!.Message.Should().Contain("EXPORT_ENABLED").And.Contain("off");
    }

    [TestMethod]
    public void One_of_the_values_that_are_allowed()
    {
        string[] formats = ["json"];
        LimitCheck.OneOf(Free, "ENABLED_REPORT_FORMATS", "JSON", formats).Should().BeNull();
        LimitCheck.OneOf(Free, "ENABLED_REPORT_FORMATS", "junit", null).Should().BeNull("null allows all");
        LimitCheck.OneOf(Free, "ENABLED_REPORT_FORMATS", "junit", formats)!.Message.Should().Contain("junit").And.Contain("json");
    }
}
