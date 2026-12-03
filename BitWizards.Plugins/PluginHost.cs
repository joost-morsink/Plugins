using System.CommandLine;
using System.CommandLine.Invocation;
using BitWizards.Plugins.Installation;
using BitWizards.Licensing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BitWizards.Plugins;

/// <summary>
/// A tool with plugins, started: the plugins are loaded, and the container has the services of the tool and of its plugins.
/// </summary>
/// <remarks>
/// Starting is in two phases. A first parse of the command line reads only <c>--plugins</c>, <c>--config</c> and <c>--set</c>; with those the
/// plugins are loaded, the configuration is built (the files, the values of <c>--set</c>, and what the modules add), and the services are registered:
/// first those of the tool, then those of the modules, which can replace them.
/// </remarks>
public sealed class PluginHost : IDisposable
{
    private readonly PluginHostOptions options;

    private PluginHost(ServiceProvider services, PluginCatalog catalog, IConfigurationRoot configuration, PluginOptions options, Licence licence, IReadOnlyList<string> licenceLines, PluginHostOptions hostOptions)
    {
        this.options = hostOptions;
        Licence = licence;
        LicenceLines = licenceLines;
        Services = services;
        Scope = services.CreateScope();
        Catalog = catalog;
        Configuration = configuration;
        Options = options;
    }

    /// <summary>The container, for the services that live as long as the tool.</summary>
    public ServiceProvider Services { get; }

    /// <summary>
    /// The scope of this run of the tool: the commands, and what they use, are resolved from it, and the <see cref="IContext{T}"/>s are its own.
    /// A command that needs a context resolves it from here, so register a <see cref="IRootCommandConfigurator"/> that does as transient or scoped.
    /// </summary>
    public IServiceScope Scope { get; }

    /// <summary>What was found in the folder of the plugins. A tool writes its <see cref="PluginCatalog.Warnings"/> to its error output.</summary>
    public PluginCatalog Catalog { get; }

    public IConfigurationRoot Configuration { get; }

    /// <summary>
    /// The licence, read once at startup: the status and the limits of the token. Without a licence it is the free tier. With <see cref="PluginHostOptions.LimitsType"/>
    /// the limits are in the container as that class (the defaults of the class with what the licence names), for the tool and its plugins to check through <see cref="LimitCheck"/>.
    /// </summary>
    public Licence Licence { get; }

    /// <summary>
    /// What a tool writes to its error output at startup about the licence: why it runs as the free tier when that is a surprise, a warning that the range ends soon,
    /// and what in the licence this version does not understand. Empty without a licence and for a plain one, so a tool can write it unconditionally.
    /// </summary>
    public IReadOnlyList<string> LicenceLines { get; }

    /// <summary>The options of every command, to declare on the root command (<see cref="ConfigureRoot"/> does).</summary>
    public PluginOptions Options { get; }

    /// <param name="args">The command line of the tool.</param>
    /// <param name="configureServices">Registers the services of the tool itself, with the configuration.</param>
    public static PluginHost Build(string[] args, PluginHostOptions options, Action<IServiceCollection, IConfiguration>? configureServices = null)
    {
        var pluginOptions = new PluginOptions();
        var parse = pluginOptions.Read(args);
        var directory = parse.GetValue(pluginOptions.Plugins) is { } given ? Path.GetFullPath(given) : options.PluginDirectoryOrDefault;

        var catalog = new PluginCatalog { Directory = directory };
        var modules = PluginLoader.LoadModules(directory, options, catalog).ToList();

        // the user's file, the files of the folder (or --config), the environment, --set: the later wins
        var builder = new ConfigurationBuilder();
        builder.AddJsonFile(Path.GetFullPath(options.UserConfigFileOrDefault), optional: true);
        var files = parse.GetValue(pluginOptions.Config) ?? [];
        foreach (var file in files)
            builder.AddJsonFile(Path.GetFullPath(file), optional: false);
        if (files.Length == 0)
            builder.AddJsonFile(Path.GetFullPath(options.ConfigFileOrDefault), optional: true);
        if (options.EnvironmentPrefixOrDefault is { Length: > 0 } prefix)
            builder.AddEnvironmentVariables(prefix);
        builder.AddInMemoryCollection((parse.GetValue(pluginOptions.Set) ?? []).Select(Pair));
        modules = modules.Where(m => Guard(m, "configure", catalog, () => m.Configure(builder))).ToList();
        var configuration = builder.Build();

        var licence = ReadLicence(options, configuration, parse.GetValue(pluginOptions.Licence));

        var services = new ServiceCollection();
        services.AddSingleton(licence);
        services.AddSingleton(licence.Status);
        var lines = licence.Status.StartupLines.ToList();
        if (options.LimitsType is { } limitsType)
        {
            var limits = licence.ReadLimits(limitsType, options.LimitsJsonOptions);
            services.AddSingleton(limitsType, limits.Value);
            lines.AddRange(limits.Notes.Select(n => $"Licence: {n}"));
        }
        services.AddSingleton(options);
        services.AddSingleton(catalog);
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(configuration);
        services.AddContext<ParseResult>();
        services.AddContext<Command>();
        if (options.PluginsCommand)
            services.AddTransient<IRootCommandConfigurator, PluginsCommandConfigurator>();
        if (options.LicenceCommand)
            services.AddTransient<IRootCommandConfigurator, LicenceCommandConfigurator>();
        if (options.InstallCommand)
            services.AddTransient<IRootCommandConfigurator, PluginInstallCommandConfigurator>();
        configureServices?.Invoke(services, configuration);
        foreach (var module in modules)
            Guard(module, "register services", catalog, () => module.RegisterServices(configuration, services));

        return new PluginHost(services.BuildServiceProvider(), catalog, configuration, pluginOptions, licence, lines, options);
    }

    private static Licence ReadLicence(PluginHostOptions options, IConfiguration configuration, string? file)
    {
        var assembly = options.ToolAssembly ?? System.Reflection.Assembly.GetEntryAssembly() ?? typeof(PluginHost).Assembly;
        var search = new LicenceSearch(options.LicenceProductOrDefault, options.Version ?? Licences.VersionOf(assembly))
        {
            File = file ?? configuration["Licence:File"],
            Token = configuration["Licence:Token"],
            Keys = options.LicenceKeys ?? new LicenceKeys(),
            ToolFolder = Path.GetDirectoryName(assembly.Location) is { Length: > 0 } folder ? folder : AppContext.BaseDirectory
        };
        return Licences.Load(options.ConfigureLicenceSearch?.Invoke(search) ?? search);
    }

    /// <summary>Declares the options of every command on the root command, and lets every <see cref="IRootCommandConfigurator"/> add its commands.</summary>
    public void ConfigureRoot(RootCommand root)
    {
        Options.AddTo(root);
        foreach (var configurator in Scope.ServiceProvider.GetServices<IRootCommandConfigurator>())
            configurator.ConfigureRootCommand(root);
    }

    /// <summary>
    /// Invokes the parsed command line, with its <c>ParseResult</c> and <c>Command</c> available as <see cref="IContext{T}"/>
    /// to what is resolved from the <see cref="Scope"/>, for as long as the command runs.
    /// </summary>
    public Task<int> InvokeAsync(ParseResult parse, InvocationConfiguration? configuration = null, CancellationToken cancellationToken = default)
    {
        WriteLicence(parse, configuration?.Error ?? Console.Error);
        return InvokeCore(parse, configuration, cancellationToken);
    }

    /// <summary>
    /// Every run says under which licence it runs (<see cref="LicenceStatus.Summary"/>: free or commercial, and to whom), then why it is the free tier when that is a surprise and a warning
    /// that the range ends soon. To the error output, so what a command writes stays its own. Not the limits (the <c>licence</c> command), and not for commands whose streams are a protocol.
    /// </summary>
    private void WriteLicence(ParseResult parse, TextWriter error)
    {
        for (var command = parse.CommandResult.Command; command is not null; command = command.Parents.OfType<Command>().FirstOrDefault())
            if (command.Name == "licence" && options.LicenceCommand || options.QuietCommands.Contains(command.Name)) return;
        WriteLicence(error);
    }

    /// <summary>
    /// The licence line and what goes with it (<see cref="LicenceStatus.Summary"/>, then <see cref="LicenceLines"/>) to <paramref name="error"/>, for a tool whose own paths end before
    /// <see cref="InvokeAsync"/> does: help without a command, a wrong command line. A command that runs gets it from <see cref="InvokeAsync"/>.
    /// </summary>
    public void WriteLicence(TextWriter error)
    {
        error.WriteLine(Licence.Status.Summary);
        foreach (var line in LicenceLines) error.WriteLine(line);
    }

    private Task<int> InvokeCore(ParseResult parse, InvocationConfiguration? configuration, CancellationToken cancellationToken)
        => Scope.ServiceProvider.GetRequiredService<IContext<ParseResult>>().RunWithContextAsync(parse, () =>
            Scope.ServiceProvider.GetRequiredService<IContext<Command>>().RunWithContextAsync(parse.CommandResult.Command, () =>
                parse.InvokeAsync(configuration, cancellationToken)));

    public void Dispose()
    {
        Scope.Dispose();
        Services.Dispose();
    }

    /// <summary>A module that fails (on a dependency it misses, say) is a warning and is left out: the tool still runs.</summary>
    private static bool Guard(IPluginModule module, string what, PluginCatalog catalog, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            catalog.Warnings.Add($"Module '{PluginLoader.NameOf(module)}' failed to {what}: {ex.Message}");
            return false;
        }
    }

    private static KeyValuePair<string, string?> Pair(string text)
        => text.IndexOf('=') is var i and >= 0 ? new(text[..i], text[(i + 1)..]) : new(text, "");
}
