using System.CommandLine;
using System.CommandLine.Invocation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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

    private static PluginHostOptions Options(string version = "0.11.0") => new("tool")
    {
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
    public async Task Without_a_licence_the_host_has_the_free_tier()
    {
        var (code, output, host) = await Run(Options(), "licence");
        using var _ = host;
        code.Should().Be(0);
        host.Licence.Status.Kind.Should().Be(LicenceKind.NoLicence);
        host.Licence.Entitlements.Should().BeSameAs(Entitlements.Free);
        output.Should().Contain("no licence: the free tier").And.Contain("MAXIMUM_NUMBER_OF_PAGES = 50");
    }

    [TestMethod]
    public async Task The_licence_option_gives_the_limits_to_the_services_and_the_command()
    {
        var path = Write(Token(limits: new { MAXIMUM_NUMBER_OF_PAGES = 777 }));
        var (_, output, host) = await Run(Options(), "licence", "--licence", path);
        using var _ = host;
        host.Licence.Status.IsLicensed.Should().BeTrue();
        host.Services.GetRequiredService<Entitlements>().Pages.Maximum.Should().Be(777);
        host.Services.GetRequiredService<LicenceStatus>().Company.Should().Be("Acme");
        output.Should().Contain("licensed to Acme (versions [0.1.0, 1))").And.Contain("MAXIMUM_NUMBER_OF_PAGES = 777").And.Contain("the licence of Acme");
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
        var (_, _, host) = await Run(Options("1.2.0"), "licence", "--licence", Write(Token()));
        using var _ = host;
        host.Licence.Status.Kind.Should().Be(LicenceKind.OutsideRange);
        host.Licence.Status.StartupLines.Should().ContainSingle().Which.Should().Contain("1.2.0").And.Contain("[0.1.0, 1)");
        host.Licence.Entitlements.Should().BeSameAs(Entitlements.Free);
    }

    [TestMethod]
    public async Task The_licence_command_in_json()
    {
        var (_, output, host) = await Run(Options(), "licence", "--format", "json", "--licence", Write(Token(limits: new { EXPORT_ENABLED = true })));
        using var _ = host;
        using var json = JsonDocument.Parse(output);
        json.RootElement.GetProperty("licensed").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("limits").GetProperty("EXPORT_ENABLED").GetBoolean().Should().BeTrue();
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
