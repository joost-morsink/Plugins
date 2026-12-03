using System.CommandLine;
using System.Text.Json;
using System.Text.Json.Nodes;
using BitWizards.Licensing;

namespace BitWizards.Plugins;

/// <summary>The <c>licence</c> command: whether the tool is licensed, for whom and for which versions, where the licence was read from, and the limits in force.</summary>
internal sealed class LicenceCommandConfigurator(Licence licence, PluginHostOptions options, IServiceProvider services) : IRootCommandConfigurator
{
    public void ConfigureRootCommand(RootCommand rootCommand)
    {
        var format = new Option<string>("--format") { Description = "text or json", DefaultValueFactory = _ => "text" };
        format.AcceptOnlyFromAmong("text", "json");
        var command = new Command("licence", "Show the licence and the limits in force") { format };
        command.SetAction(parse =>
        {
            var output = parse.InvocationConfiguration.Output;
            var limits = Limits();
            if (parse.GetValue(format) == "json") WriteJson(licence, limits, output);
            else WriteText(licence, limits, output);
            return 0;
        });
        rootCommand.Subcommands.Add(command);
    }

    /// <summary>The limits in force as the tool has them (its class, with the defaults and the licence), or what the token says when the tool has no class.</summary>
    private JsonObject Limits()
        => options.LimitsType is { } type && services.GetService(type) is { } value
            ? JsonSerializer.SerializeToNode(value, type, options.LimitsJsonOptions ?? LicenceJson.Options) as JsonObject ?? []
            : licence.Limits;

    internal static void WriteText(Licence licence, JsonObject limits, TextWriter writer)
    {
        var s = licence.Status;
        writer.WriteLine($"{s.Product} {s.Version}: " + s.Kind switch
        {
            LicenceKind.Licensed => $"licensed to {s.Company} (versions {s.Covers})",
            LicenceKind.NoLicence => "no licence: the free tier",
            _ => "the free tier (the licence does not apply)"
        });
        if (s.Origin is not null) writer.WriteLine($"Read from: {s.Origin}");
        foreach (var line in s.StartupLines) writer.WriteLine(line);
        writer.WriteLine($"Limits ({licence.Source}):");
        foreach (var (name, value) in limits)
            writer.WriteLine($"  {name} = {value?.ToJsonString() ?? "null"}");
    }

    internal static void WriteJson(Licence licence, JsonObject limits, TextWriter writer)
    {
        var s = licence.Status;
        writer.WriteLine(JsonSerializer.Serialize(new
        {
            product = s.Product, version = s.Version, status = s.Kind.ToString(), licensed = s.IsLicensed, company = s.Company, range = s.Range, perpetual = s.Perpetual, expires = s.Expires, range_expires = s.TermExpires,
            origin = s.Origin, problem = s.Problem, warning = s.Warning, source = licence.Source, limits
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
