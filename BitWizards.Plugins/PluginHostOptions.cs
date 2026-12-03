using System.Reflection;

namespace BitWizards.Plugins;

/// <summary>What a tool tells about itself to host plugins.</summary>
public sealed class PluginHostOptions
{
    /// <param name="toolName">The name of the tool, such as <c>ks</c>: it names the plugin folder and the configuration file.</param>
    public PluginHostOptions(string toolName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        ToolName = toolName;
    }

    public string ToolName { get; }

    /// <summary>
    /// The folder with the plugins when <c>--plugins</c> is not given: <c>&lt;tool&gt;-plugins</c> next to the tool by default
    /// (<see cref="PluginDirectories.NextToTool"/>), which an update of the tool resets; <see cref="PluginDirectories.PerUser"/> does not.
    /// </summary>
    public string DefaultPluginDirectory { get; init; } = "";

    /// <summary>The configuration file that is used when <c>--config</c> is not given, if it is there: <c>&lt;tool&gt;.json</c> in the current directory.</summary>
    public string DefaultConfigFile { get; init; } = "";

    /// <summary>
    /// The configuration file of the user, read first when it is there, so that everything else wins over it: <c>&lt;tool&gt;.json</c> in the configuration folder of the tool for the user
    /// (<see cref="PluginConfigFiles.PerUser"/>: <c>~/.config/&lt;tool&gt;</c>, <c>%APPDATA%\&lt;tool&gt;</c>) by default. For what is the same for every folder the tool runs in on the machine,
    /// such as the address of a service. It is read with <c>--config</c> too.
    /// </summary>
    public string DefaultUserConfigFile { get; init; } = "";

    /// <summary>
    /// The prefix of the environment variables that are configuration (after the files, before <c>--set</c>): <c>&lt;TOOL&gt;_</c> by default, so <c>GIKI_Services__PlantUml</c> is <c>Services:PlantUml</c>
    /// of the tool <c>giki</c>. <c>""</c> reads none.
    /// </summary>
    public string? EnvironmentPrefix { get; init; }

    /// <summary>
    /// Commands (by name, at any level) that do not write the licence line on a run, because their streams are a protocol (<c>lsp</c>, <c>dap</c>). The <c>licence</c> command is always
    /// quiet: it shows the licence itself.
    /// </summary>
    public IReadOnlyCollection<string> QuietCommands { get; init; } = [];

    /// <summary>The product in the licence (<c>ks</c>, <c>asma</c>, <c>giki</c>, <c>giki-web</c>); the name of the tool by default.</summary>
    public string? LicenceProduct { get; init; }

    /// <summary>The version of the product that the licence is checked for (semver); the informational version of <see cref="ToolAssembly"/> by default.</summary>
    public string? Version { get; init; }

    /// <summary>
    /// The limits class of the tool: a class with a public parameterless constructor whose property initialisers are the free tier. The host reads it from the licence
    /// at startup (the defaults, with what the licence names) and registers it as a service, so a tool or a plugin asks for it. Without one, only the status is known.
    /// </summary>
    public Type? LimitsType { get; init; }

    /// <summary>The options (names, converters) to read <see cref="LimitsType"/> with; <see cref="BitWizards.Licensing.LicenceJson.Options"/> by default.</summary>
    public System.Text.Json.JsonSerializerOptions? LimitsJsonOptions { get; init; }

    /// <summary>
    /// The public keys that this tool checks licences against (<see cref="BitWizards.Licensing.LicenceKeys.FromSubjectPublicKeyInfo"/>): every product that checks licences ships
    /// its own, the library holds none. Without them no token is valid and the tool runs as the free tier.
    /// </summary>
    public BitWizards.Licensing.LicenceKeys? LicenceKeys { get; init; }

    /// <summary>Changes where and how the licence is looked for, for a tool that wants other keys or another clock (tests).</summary>
    public Func<BitWizards.Licensing.LicenceSearch, BitWizards.Licensing.LicenceSearch>? ConfigureLicenceSearch { get; init; }

    /// <summary>Whether the <c>licence</c> command is added to the tool: the status of the licence and the limits in force.</summary>
    public bool LicenceCommand { get; init; } = true;

    /// <summary>Whether the <c>plugins list</c> command is added to the tool.</summary>
    public bool PluginsCommand { get; init; } = true;

    /// <summary>Whether the <c>install</c> command is added to the tool: it installs a NuGet package, with its dependencies, into the plugin folder.</summary>
    public bool InstallCommand { get; init; } = true;

    /// <summary>
    /// The assembly of the tool (default: the entry assembly). Its <c>deps.json</c> tells which packages the tool has, which <c>install</c> does not install again,
    /// and its version tells whether the tool is a prerelease, which allows prerelease packages.
    /// </summary>
    public Assembly? ToolAssembly { get; init; }

    /// <summary>
    /// The assemblies that plugins are built against, whose major version they must have: a plugin that references another major version is skipped.
    /// The assembly of this library is there already; a tool adds its own contract (<c>Contracts.Add(typeof(IKsCommand).Assembly.GetName())</c>).
    /// </summary>
    public IList<AssemblyName> Contracts { get; } = [typeof(IPluginModule).Assembly.GetName()];

    /// <summary>
    /// Ways to find modules in an assembly other than <see cref="PluginModuleAttribute"/>, for a tool whose plugins declare their modules with an attribute of its own
    /// (one that does not reference this library): each function turns what an assembly declares into modules, such as by wrapping them. They are consulted
    /// for every assembly of the plugin folder, in addition to <see cref="PluginModuleAttribute"/>; an assembly that yields a module by either is a plugin.
    /// A function that throws makes that plugin fail, with a warning, as a module that can not be created does.
    /// </summary>
    public IList<Func<Assembly, IEnumerable<IPluginModule>>> ModuleDiscovery { get; } = [];

    internal string LicenceProductOrDefault => LicenceProduct is { Length: > 0 } product ? product : ToolName;

    internal string PluginDirectoryOrDefault => DefaultPluginDirectory is { Length: > 0 } directory ? directory : PluginDirectories.NextToTool(ToolName);

    internal string ConfigFileOrDefault => DefaultConfigFile is { Length: > 0 } file ? file : $"{ToolName}.json";

    internal string UserConfigFileOrDefault => DefaultUserConfigFile is { Length: > 0 } file ? file : PluginConfigFiles.PerUser(ToolName);

    internal string EnvironmentPrefixOrDefault => EnvironmentPrefix ?? ToolName.ToUpperInvariant().Replace('-', '_').Replace('.', '_') + "_";
}

/// <summary>Where the configuration of a tool can be.</summary>
public static class PluginConfigFiles
{
    /// <summary>
    /// <c>&lt;tool&gt;.json</c> in the configuration folder of the tool for the user: <c>%APPDATA%\&lt;tool&gt;</c> on Windows, <c>$XDG_CONFIG_HOME/&lt;tool&gt;</c> or
    /// <c>~/.config/&lt;tool&gt;</c> on Linux and macOS, beside the folder of the licence. (Not <c>Environment.SpecialFolder.ApplicationData</c> there: on macOS that is
    /// <c>~/Library/Application Support</c>.)
    /// </summary>
    public static string PerUser(string toolName)
        => PerUser(toolName, OperatingSystem.IsWindows(), Environment.GetEnvironmentVariable,
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    internal static string PerUser(string toolName, bool windows, Func<string, string?> environment, string applicationData, string home)
        => Path.Combine(windows ? applicationData : environment("XDG_CONFIG_HOME") is { Length: > 0 } xdg ? xdg : Path.Combine(home, ".config"),
            toolName, $"{toolName}.json");
}

/// <summary>Where the plugins of a tool can be.</summary>
public static class PluginDirectories
{
    /// <summary><c>&lt;tool&gt;-plugins</c> in the folder of the tool. It is lost when the tool is updated.</summary>
    public static string NextToTool(string toolName) => Path.Combine(AppContext.BaseDirectory, $"{toolName}-plugins");

    /// <summary>
    /// <c>plugins</c> in the data folder of the tool for the user: <c>%LOCALAPPDATA%\&lt;tool&gt;</c> on Windows, <c>~/.local/share/&lt;tool&gt;</c> (or under
    /// <c>$XDG_DATA_HOME</c>) on Linux, <c>~/Library/Application Support/&lt;tool&gt;</c> on macOS.
    /// </summary>
    public static string PerUser(string toolName)
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), toolName, "plugins");
}
