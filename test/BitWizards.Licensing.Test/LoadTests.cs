using AwesomeAssertions;

namespace BitWizards.Licensing.Test;

[TestClass]
public class LoadTests
{
    private readonly Issuer _issuer = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bitwizards-licensing-tests", Guid.NewGuid().ToString("N")[..8]);

    private string Token(string company = "Acme", string range = "[0.1.0, 1)")
        => _issuer.Token(new { company, products = new { ks = range } });

    private LicenceSearch Search(Dictionary<string, string>? environment = null) => new("ks", "0.11.0")
    {
        Keys = _issuer.Keys,
        Environment = name => environment?.GetValueOrDefault(name),
        UserFolder = Path.Combine(_folder, "user"),
        ToolFolder = Path.Combine(_folder, "tool"),
        Now = () => new DateTimeOffset(2026, 11, 23, 0, 0, 0, TimeSpan.Zero)
    };

    private string Write(string folder, string content, string name = Licences.FileName)
    {
        Directory.CreateDirectory(Path.Combine(_folder, folder));
        var path = Path.Combine(_folder, folder, name);
        File.WriteAllText(path, content + "\n");
        return path;
    }

    [TestMethod]
    public void Without_a_licence_it_is_the_free_tier_and_says_nothing()
    {
        var licence = Licences.Load(Search());
        licence.Status.Kind.Should().Be(LicenceKind.NoLicence);
        licence.Status.StartupLines.Should().BeEmpty();
        licence.Source.Should().Be("the free tier");
    }

    [TestMethod]
    public void The_variable_with_the_token()
        => Licences.Load(Search(new() { [Licences.TokenVariable] = Token() })).Status.Origin.Should().Contain("BITWIZARDS_LICENCE");

    [TestMethod]
    public void The_variable_with_a_file()
    {
        var path = Write("elsewhere", Token(), "mine.jwt");
        var licence = Licences.Load(Search(new() { [Licences.FileVariable] = path }));
        licence.Status.IsLicensed.Should().BeTrue();
        licence.Status.Origin.Should().Contain(path);
    }

    [TestMethod]
    public void The_order_is_the_file_asked_for_then_the_configuration_then_the_environment_then_the_user_then_the_tool()
    {
        Write("tool", Token("Tool"));
        Licences.Load(Search()).Status.Company.Should().Be("Tool");
        Write("user", Token("User"));
        Licences.Load(Search()).Status.Company.Should().Be("User");
        Licences.Load(Search(new() { [Licences.TokenVariable] = Token("Environment") })).Status.Company.Should().Be("Environment");
        (Search(new() { [Licences.TokenVariable] = Token("Environment") }) with { Token = Token("Configuration") })
            .Pipe(Licences.Load).Status.Company.Should().Be("Configuration");
        var asked = Write("asked", Token("Asked"), "x.jwt");
        (Search(new() { [Licences.TokenVariable] = Token("Environment") }) with { Token = Token("Configuration"), File = asked })
            .Pipe(Licences.Load).Status.Company.Should().Be("Asked");
    }

    [TestMethod]
    public void A_file_that_was_asked_for_and_is_missing_is_an_invalid_licence_and_does_not_fall_through()
    {
        Write("user", Token("User"));
        var licence = Licences.Load(Search() with { File = Path.Combine(_folder, "nothing.jwt") });
        licence.Status.Kind.Should().Be(LicenceKind.Invalid);
        licence.Status.Problem.Should().Contain("cannot be read");
        licence.Source.Should().Be("the free tier");
    }

    [TestMethod]
    public void An_invalid_licence_in_the_user_folder_does_not_fall_through_to_the_tool_folder()
    {
        Write("tool", Token("Tool"));
        Write("user", "garbage");
        Licences.Load(Search()).Status.Kind.Should().Be(LicenceKind.Invalid);
    }

    [TestMethod]
    public void The_project_is_not_looked_at()
    {
        var project = Directory.GetCurrentDirectory();
        File.Exists(Path.Combine(project, Licences.FileName)).Should().BeFalse();
        Licences.Load(Search()).Status.Kind.Should().Be(LicenceKind.NoLicence);
    }

    [TestMethod]
    public void The_folder_of_the_user_is_dot_config_on_linux_and_macos_and_appdata_on_windows()
    {
        Licences.UserFolderFor(false, _ => null, "/home/u/Library/Application Support", "/home/u").Should().Be(Path.Combine("/home/u", ".config", "bitwizards"));
        Licences.UserFolderFor(false, n => n == "XDG_CONFIG_HOME" ? "/xdg" : null, "/home/u/Library/Application Support", "/home/u").Should().Be(Path.Combine("/xdg", "bitwizards"));
        Licences.UserFolderFor(true, _ => null, @"C:\Users\u\AppData\Roaming", @"C:\Users\u").Should().Be(Path.Combine(@"C:\Users\u\AppData\Roaming", "bitwizards"));
    }

    [TestMethod]
    public void The_version_of_an_assembly_without_the_build_metadata()
        => Licences.VersionOf(typeof(Licences).Assembly).Should().NotContain("+").And.MatchRegex(@"^\d+\.\d+\.\d+");
}

internal static class PipeExtensions
{
    public static TResult Pipe<T, TResult>(this T value, Func<T, TResult> f) => f(value);
}
