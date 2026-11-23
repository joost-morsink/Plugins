using System.CommandLine;
using System.Text.Json;
using BitWizards.Licensing;

namespace BitWizards.Plugins;

/// <summary>The <c>licence</c> command: whether the tool is licensed, for whom and for which versions, where the licence was read from, and the limits in force.</summary>
internal sealed class LicenceCommandConfigurator(Licence licence) : IRootCommandConfigurator
{
    public void ConfigureRootCommand(RootCommand rootCommand)
    {
        var format = new Option<string>("--format") { Description = "text or json", DefaultValueFactory = _ => "text" };
        format.AcceptOnlyFromAmong("text", "json");
        var command = new Command("licence", "Show the licence and the limits in force") { format };
        command.SetAction(parse =>
        {
            var output = parse.InvocationConfiguration.Output;
            if (parse.GetValue(format) == "json") WriteJson(licence, output);
            else WriteText(licence, output);
            return 0;
        });
        rootCommand.Subcommands.Add(command);
    }

    internal static void WriteText(Licence licence, TextWriter writer)
    {
        var s = licence.Status;
        writer.WriteLine($"{s.Product} {s.Version}: " + s.Kind switch
        {
            LicenceKind.Licensed => $"licensed to {s.Company} (versions {s.Range})",
            LicenceKind.NoLicence => "no licence: the free tier",
            _ => "the free tier (the licence does not apply)"
        });
        if (s.Origin is not null) writer.WriteLine($"Read from: {s.Origin}");
        foreach (var line in s.StartupLines) writer.WriteLine(line);
        writer.WriteLine($"Limits ({licence.Entitlements.Source}):");
        foreach (var limit in licence.Entitlements.All)
            writer.WriteLine($"  {limit.Name} = {limit.Describe()}");
    }

    internal static void WriteJson(Licence licence, TextWriter writer)
    {
        var s = licence.Status;
        writer.WriteLine(JsonSerializer.Serialize(new
        {
            product = s.Product, version = s.Version, status = s.Kind.ToString(), licensed = s.IsLicensed, company = s.Company, range = s.Range,
            origin = s.Origin, problem = s.Problem, warning = s.Warning, notes = s.Notes,
            source = licence.Entitlements.Source,
            limits = licence.Entitlements.All.ToDictionary(l => l.Name, l => l switch
            {
                CountLimit c => (object?)c.Maximum,
                FlagLimit f => f.Enabled,
                ListLimit list => list.Allowed,
                _ => null
            })
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
