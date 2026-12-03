using System.CommandLine;
using System.CommandLine.Invocation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AwesomeAssertions;
using BitWizards.Licensing;
using Microsoft.Extensions.DependencyInjection;

namespace BitWizards.Plugins.Test;

[TestClass]
public class LicenceTests
{
    private static readonly ECDsa Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "bitwizards-plugin-tests", "licence-" + Guid.NewGuid().ToString("N")[..8]);

    private static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string Encode(string text) => Encode(Encoding.UTF8.GetBytes(text));

    private static string Token(string range = "[0.1.0, 1)", object? limits = null)
    {
        var input = Encode("""{"alg":"ES256","kid":"t"}""") + "." + Encode(JsonSerializer.Serialize(new { company = "Acme", products = new { tool = range }, limits }));
        return input + "." + Encode(Key.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    }

    /// <summary>What a tool has as limits: the free tier is what the initialisers say.</summary>
    public sealed class ToolLimits : BitWizards.Licensing.ProductLimits
    {
        [JsonPropertyName("MAXIMUM_NUMBER_OF_PAGES")]
        public long? MaximumNumberOfPages { get; init; } = 50;
        public bool Export { get; init; }
    }

    private static PluginHostOptions Options(string version = "0.11.0") => new("tool")
    {
        LimitsType = typeof(ToolLimits),
        DefaultConfigFile = Path.Combine(Folder, "none.json"),
        DefaultUserConfigFile = Path.Combine(Folder, "none-of-the-user.json"),
        EnvironmentPrefix = "",
        Version = version,
        // the keys, and no look at the licence of whoever runs the tests
        ConfigureLicenceSearch = search => search with
        {
            Keys = new LicenceKeys().Add("t", Key), Environment = _ => null, UserFolder = Path.Combine(Folder, "user"), ToolFolder = Path.Combine(Folder, "tool")
        }
    };

    private static string Write(string token)
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, Guid.NewGuid().ToString("N")[..6] + ".jwt");
        File.WriteAllText(path, token);
        return path;
    }

    private static async Task<(int Code, string Output, PluginHost Host)> Run(PluginHostOptions options, params string[] args)
    {
        var folder = Path.Combine(Folder, "plugins");
        Directory.CreateDirectory(folder);
        string[] line = [.. args, "--plugins", folder];
        var host = PluginHost.Build(line, options);
        var root = new RootCommand("tool");
        host.ConfigureRoot(root);
        var output = new StringWriter();
        var code = await host.InvokeAsync(root.Parse(line), new InvocationConfiguration { Output = output, Error = new StringWriter() });
        return (code, output.ToString().Replace("\r\n", "\n"), host);
    }

    [TestMethod]
    public async Task Without_a_licence_the_host_has_the_free_tier_and_the_defaults_of_the_class()
    {
        var (code, output, host) = await Run(Options(), "licence");
        using var _ = host;
        code.Should().Be(0);
        host.Licence.Status.Kind.Should().Be(LicenceKind.NoLicence);
        host.Licence.Limits.Should().BeEmpty();
        host.Services.GetRequiredService<ToolLimits>().MaximumNumberOfPages.Should().Be(50);
        host.LicenceLines.Should().BeEmpty();
        output.Should().Contain("no licence: the free tier").And.Contain("MAXIMUM_NUMBER_OF_PAGES = 50").And.Contain("Export = false");
    }

    [TestMethod]
    public async Task The_licence_option_gives_the_limits_to_the_services_and_the_command()
    {
        var path = Write(Token(limits: new { MAXIMUM_NUMBER_OF_PAGES = 777 }));
        var (_, output, host) = await Run(Options(), "licence", "--licence", path);
        using var _ = host;
        host.Licence.Status.IsLicensed.Should().BeTrue();
        host.Services.GetRequiredService<ToolLimits>().MaximumNumberOfPages.Should().Be(777);
        host.Services.GetRequiredService<ToolLimits>().Export.Should().BeFalse("what the licence does not name stays what the class has");
        host.Services.GetRequiredService<LicenceStatus>().Company.Should().Be("Acme");
        output.Should().Contain("licensed to Acme (versions [0.1.0, 1))").And.Contain("MAXIMUM_NUMBER_OF_PAGES = 777").And.Contain("the licence of Acme");
    }

    [TestMethod]
    public async Task The_keys_of_the_tool_decide_which_licences_are_valid()
    {
        var path = Write(Token());
        var own = Options();
        // the keys come from the options of the tool, not from the library (which holds none)
        var keyed = new PluginHostOptions("tool")
        {
            DefaultConfigFile = own.DefaultConfigFile, DefaultUserConfigFile = own.DefaultUserConfigFile, EnvironmentPrefix = "", Version = "0.11.0",
            LicenceKeys = new LicenceKeys().Add("t", Key),
            ConfigureLicenceSearch = search => search with { Environment = _ => null, UserFolder = null, ToolFolder = null }
        };
        var (_, _, withKeys) = await Run(keyed, "licence", "--licence", path);
        using (withKeys) withKeys.Licence.Status.IsLicensed.Should().BeTrue();

        var keyless = new PluginHostOptions("tool")
        {
            DefaultConfigFile = own.DefaultConfigFile, DefaultUserConfigFile = own.DefaultUserConfigFile, EnvironmentPrefix = "", Version = "0.11.0",
            ConfigureLicenceSearch = search => search with { Environment = _ => null, UserFolder = null, ToolFolder = null }
        };
        var (_, _, without) = await Run(keyless, "licence", "--licence", path);
        using (without) without.Licence.Status.IsLicensed.Should().BeFalse("a tool that ships no keys can verify nothing");
    }

    private static async Task<(string Error, string Output)> RunWithError(PluginHostOptions options, params string[] args)
    {
        var folder = Path.Combine(Folder, "plugins");
        Directory.CreateDirectory(folder);
        string[] line = [.. args, "--plugins", folder];
        using var host = PluginHost.Build(line, options);
        var root = new RootCommand("tool");
        var work = new Command("work");
        work.SetAction(p => { p.InvocationConfiguration.Output.WriteLine("work done"); return 0; });
        var lsp = new Command("lsp");
        lsp.SetAction(_ => 0);
        root.Subcommands.Add(work);
        root.Subcommands.Add(lsp);
        host.ConfigureRoot(root);
        var error = new StringWriter();
        var output = new StringWriter();
        await host.InvokeAsync(root.Parse(line), new InvocationConfiguration { Output = output, Error = error });
        return (error.ToString().Replace("\r\n", "\n"), output.ToString().Replace("\r\n", "\n"));
    }

    [TestMethod]
    public async Task Every_run_says_free_without_a_licence_and_nothing_about_limits()
    {
        var (error, output) = await RunWithError(Options(), "work");
        error.Should().Be("Licence: Free\n");
        output.Should().Be("work done\n", "the output of the command is its own");
    }

    [TestMethod]
    public async Task Every_run_says_commercial_and_to_whom_with_a_licence()
    {
        var path = Write(Token(limits: new { MAXIMUM_NUMBER_OF_PAGES = 777 }));
        var (error, _) = await RunWithError(Options(), "work", "--licence", path);
        error.Should().Be("Licence: Commercial, licensed to Acme\n", "the limits are for the licence command");
    }

    [TestMethod]
    public async Task A_licence_that_does_not_apply_is_free_with_the_reason()
    {
        var path = Write(Token(range: "[2.0.0, 3)"));
        var (error, _) = await RunWithError(Options(), "work", "--licence", path);
        error.Should().StartWith("Licence: Free\nLicence: ").And.Contain("free tier");
    }

    [TestMethod]
    public async Task The_licence_command_and_the_quiet_commands_do_not_repeat_it()
    {
        (await RunWithError(Options(), "licence")).Error.Should().BeEmpty("the licence command shows the licence itself");
        var quiet = new PluginHostOptions("tool")
        {
            DefaultConfigFile = Options().DefaultConfigFile, DefaultUserConfigFile = Options().DefaultUserConfigFile, EnvironmentPrefix = "", Version = "0.11.0",
            QuietCommands = ["lsp"],
            // and no look at the licence of whoever runs the tests
            ConfigureLicenceSearch = search => search with { Environment = _ => null, UserFolder = null, ToolFolder = null }
        };
        (await RunWithError(quiet, "lsp")).Error.Should().BeEmpty("the streams of a language server are a protocol");
        (await RunWithError(quiet, "work")).Error.Should().Be("Licence: Free\n");
    }

    [TestMethod]
    public async Task Limits_that_do_not_fit_are_lines_for_the_error_output_and_the_rest_applies()
    {
        var path = Write(Token(limits: new { MAXIMUM_NUMBER_OF_HOLOGRAMS = 3, Export = true }));
        var (_, _, host) = await Run(Options(), "licence", "--licence", path);
        using var _ = host;
        host.Services.GetRequiredService<ToolLimits>().Export.Should().BeTrue();
        host.LicenceLines.Should().ContainSingle().Which.Should().Contain("HOLOGRAMS");
    }

    [TestMethod]
    public async Task A_tool_without_a_limits_class_shows_the_limits_of_the_token()
    {
        var options = new PluginHostOptions("tool")
        {
            Version = "0.11.0", DefaultConfigFile = Path.Combine(Folder, "none.json"), DefaultUserConfigFile = Path.Combine(Folder, "none2.json"),
            ConfigureLicenceSearch = Options().ConfigureLicenceSearch
        };
        var (_, output, host) = await Run(options, "licence", "--licence", Write(Token(limits: new { Anything = 1 })));
        using var _ = host;
        output.Should().Contain("Anything = 1");
    }

    [TestMethod]
    public async Task The_licence_can_come_from_the_configuration()
    {
        var path = Write(Token());
        var (_, _, host) = await Run(Options(), "licence", "--set", $"Licence:File={path}");
        using var _ = host;
        host.Licence.Status.IsLicensed.Should().BeTrue();
    }

    [TestMethod]
    public async Task A_version_outside_the_range_is_the_free_tier_with_a_line_for_the_error_output()
    {
        var (_, _, host) = await Run(Options("1.2.0"), "licence", "--licence", Write(Token(limits: new { Export = true })));
        using var _ = host;
        host.Licence.Status.Kind.Should().Be(LicenceKind.OutsideRange);
        host.LicenceLines.Should().ContainSingle().Which.Should().Contain("1.2.0").And.Contain("[0.1.0, 1)");
        host.Services.GetRequiredService<ToolLimits>().Export.Should().BeFalse("outside the range it is the free tier, whatever the token says");
    }

    [TestMethod]
    public async Task The_licence_command_in_json()
    {
        var (_, output, host) = await Run(Options(), "licence", "--format", "json", "--licence", Write(Token(limits: new { Export = true })));
        using var _ = host;
        using var json = JsonDocument.Parse(output);
        json.RootElement.GetProperty("licensed").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("limits").GetProperty("Export").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("limits").GetProperty("MAXIMUM_NUMBER_OF_PAGES").GetInt64().Should().Be(50);
    }

    [TestMethod]
    public async Task The_licence_command_can_be_left_out()
    {
        var options = new PluginHostOptions("tool")
        {
            LicenceCommand = false, Version = "0.11.0", DefaultConfigFile = Path.Combine(Folder, "none.json"), DefaultUserConfigFile = Path.Combine(Folder, "none2.json"),
            ConfigureLicenceSearch = Options().ConfigureLicenceSearch
        };
        using var host = PluginHost.Build([], options);
        var root = new RootCommand("tool");
        host.ConfigureRoot(root);
        root.Subcommands.Select(c => c.Name).Should().NotContain("licence");
    }
}
