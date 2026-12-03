using System.Reflection;

namespace BitWizards.Licensing;

/// <summary>Where and how a tool looks for its licence.</summary>
/// <param name="Product">The product in the licence: <c>ks</c>, <c>asma</c>, <c>giki</c>, <c>giki-web</c>.</param>
/// <param name="Version">The version of the product (semver; <see cref="Licences.VersionOf"/> reads it from an assembly).</param>
public sealed record LicenceSearch(string Product, string Version)
{
    /// <summary>A licence file that is asked for (<c>--licence</c>, or <c>Licence:File</c> in a configuration): first, and a file that cannot be read is an invalid licence.</summary>
    public string? File { get; init; }
    /// <summary>The token itself, from a configuration (<c>Licence:Token</c>); after <see cref="File"/>.</summary>
    public string? Token { get; init; }
    /// <summary>The environment, for <c>BITWIZARDS_LICENCE</c> (the token) and <c>BITWIZARDS_LICENCE_FILE</c>.</summary>
    public Func<string, string?> Environment { get; init; } = System.Environment.GetEnvironmentVariable;
    /// <summary><c>licence.jwt</c> in this folder: one folder for all tools of the user. Default: <c>bitwizards</c> in the configuration folder of the user.</summary>
    public string? UserFolder { get; init; } = Licences.UserFolder;
    /// <summary><c>licence.jwt</c> in this folder: the folder of the tool. Default: where the tool is.</summary>
    public string? ToolFolder { get; init; } = AppContext.BaseDirectory;
    /// <summary>The public keys of the product that checks the licence. None (the default) means no token is valid and everything is the free tier.</summary>
    public LicenceKeys Keys { get; init; } = new();
    public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.UtcNow;
}

/// <summary>Finding the licence and reading it. Never throws, never blocks: no licence, or one that cannot be used, is the free tier.</summary>
public static class Licences
{
    public const string FileName = "licence.jwt";
    public const string TokenVariable = "BITWIZARDS_LICENCE";
    public const string FileVariable = "BITWIZARDS_LICENCE_FILE";

    /// <summary>
    /// <c>bitwizards</c> in the configuration folder of the user: <c>%APPDATA%\bitwizards</c> on Windows, <c>$XDG_CONFIG_HOME/bitwizards</c> or <c>~/.config/bitwizards</c> on Linux and macOS.
    /// (Not <c>Environment.SpecialFolder.ApplicationData</c> there: on macOS that is <c>~/Library/Application Support</c>, where nobody puts a file.)
    /// </summary>
    public static string UserFolder { get; } = UserFolderFor(OperatingSystem.IsWindows(), Environment.GetEnvironmentVariable,
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    internal static string UserFolderFor(bool windows, Func<string, string?> environment, string applicationData, string home)
        => windows ? Path.Combine(applicationData, "bitwizards")
            : Path.Combine(environment("XDG_CONFIG_HOME") is { Length: > 0 } xdg ? xdg : Path.Combine(home, ".config"), "bitwizards");

    /// <summary>
    /// Looks in this order, and the first that is given wins (an invalid licence is a status, it does not fall through to the next):
    /// the file that was asked for, the token from a configuration, the environment (the token, then a file), the file of the user, the file of the tool.
    /// The project or the repository is not looked at: a licence is the company's, and a clone would copy it.
    /// </summary>
    public static Licence Load(LicenceSearch search)
    {
        var (token, origin, error) = Find(search);
        if (error is not null)
            return new Licence(new LicenceStatus(LicenceKind.Invalid, search.Product, search.Version)
            {
                Origin = origin, Problem = $"the licence cannot be read ({error}), so {search.Product} runs as the free tier"
            }, Licence.FreeTierName, []);
        if (token is null)
            return Licence.FreeBecause(new LicenceStatus(LicenceKind.NoLicence, search.Product, search.Version));
        return LicenceValidator.Validate(token, search.Product, search.Version, search.Now(), search.Keys, origin);
    }

    private static (string? Token, string? Origin, string? Error) Find(LicenceSearch search)
    {
        if (search.File is { Length: > 0 } file) return Read(file, $"file {file}");
        if (search.Token is { Length: > 0 } token) return (token.Trim(), "the configuration", null);
        if (search.Environment(TokenVariable) is { Length: > 0 } fromVariable) return (fromVariable.Trim(), $"variable {TokenVariable}", null);
        if (search.Environment(FileVariable) is { Length: > 0 } fileVariable) return Read(fileVariable, $"file {fileVariable} ({FileVariable})");
        foreach (var folder in new[] { search.UserFolder, search.ToolFolder })
            if (folder is { Length: > 0 } && Path.Combine(folder, FileName) is var candidate && System.IO.File.Exists(candidate))
                return Read(candidate, $"file {candidate}");
        return (null, null, null);
    }

    private static (string? Token, string? Origin, string? Error) Read(string path, string origin)
    {
        try
        {
            return (System.IO.File.ReadAllText(path).Trim(), origin, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, origin, ex.Message);
        }
    }

    /// <summary>The version of a product as an assembly says it: the informational version, without the build metadata.</summary>
    public static string VersionOf(Assembly assembly)
    {
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        return version.IndexOf('+') is var plus and >= 0 ? version[..plus] : version;
    }
}
