using System.CommandLine;
using System.CommandLine.Invocation;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BitWizards.Licensing.Tool;

/// <summary>
/// <c>bwlic</c>: <c>keys new</c> makes a key pair, <c>issue</c> signs a licence, <c>inspect</c> shows what a token says (without trusting it), and <c>check</c> asks what
/// a token grants for a product and version, as the products do. Exit codes as in the tools: 0 done, 2 not carried out (usage, a file, claims that are wrong),
/// 3 for <c>check</c> when the licence does not apply (the free tier).
/// </summary>
public static class LicenceTool
{
    public static async Task<int> Run(string[] args, TextWriter output, TextWriter error)
    {
        var root = new RootCommand("Issue licences: make a key pair, sign a licence, look at a token.");
        root.Subcommands.Add(Keys());
        root.Subcommands.Add(Issue());
        root.Subcommands.Add(Inspect());
        root.Subcommands.Add(Check());
        var parse = root.Parse(args);
        if (parse.Errors.Count > 0)
        {
            foreach (var e in parse.Errors) error.WriteLine(e.Message);
            return 2;
        }
        try
        {
            return await parse.InvokeAsync(new InvocationConfiguration { Output = output, Error = error });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or JsonException or System.Security.Cryptography.CryptographicException)
        {
            error.WriteLine($"bwlic: {ex.Message}");
            return 2;
        }
    }

    /// <summary>The action of a command, where what cannot be carried out (a file, a key, claims that are wrong) is a line on the error output and exit code 2.</summary>
    private static void Act(Command command, Func<ParseResult, int> action)
        => command.SetAction(parse =>
        {
            try
            {
                return action(parse);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or JsonException or System.Security.Cryptography.CryptographicException)
            {
                parse.InvocationConfiguration.Error.WriteLine($"bwlic: {ex.Message}");
                return 2;
            }
        });

    private static Command Keys()
    {
        var kid = new Option<string>("--kid") { Description = "The id of the key: it is in the token, and names the key in the product.", Required = true };
        var directory = new Option<string>("--out", "-o") { Description = "The folder for the key files.", DefaultValueFactory = _ => "." };
        var create = new Command("new", "Make a key pair (ECDSA P-256) and write both halves; never over an existing file") { kid, directory };
        Act(create, parse =>
        {
            var id = parse.GetValue(kid)!;
            if (!KeyFiles.IsKeyId(id))
            {
                parse.InvocationConfiguration.Error.WriteLine("bwlic: a key id is letters, digits, '-', '_' and '.'.");
                return 2;
            }
            var (privatePath, publicPath, embedded) = KeyFiles.Generate(id, parse.GetValue(directory)!);
            var o = parse.InvocationConfiguration.Output;
            o.WriteLine($"Private key: {privatePath}");
            o.WriteLine("  Keep it secret: in a key vault or password manager, never in a repository. A licence is only as trustworthy as this file.");
            o.WriteLine($"Public key:  {publicPath}");
            o.WriteLine("To ship it in each product that checks licences (PluginHostOptions.LicenceKeys, with the kid and this base64 in the product's own key list):");
            o.WriteLine($"  [\"{id}\"] = \"{embedded}\"");
            return 0;
        });
        return new Command("keys", "Keys") { Subcommands = { create } };
    }

    private static readonly Option<string[]> ProductOption = Many("--product", "A product and the versions it is licensed for: ks=[0.1.0,1) (ks, asma, giki, giki-web).");

    private static readonly Option<string[]> PerpetualOption = Many("--perpetual", "A product and the versions it is licensed for without an end, whatever --expires says: ks=[0.1.0,0.5).");

    private static Option<string[]> Many(string name, string description) => new(name) { Description = description, AllowMultipleArgumentsPerToken = false };

    private static Command Issue()
    {
        var key = new Option<string>("--key") { Description = "The private key file (PEM) to sign with.", Required = true };
        var kid = new Option<string>("--kid") { Description = "The id of that key, as the products know it.", Required = true };
        var company = new Option<string?>("--company") { Description = "Who the licence is for." };
        var warn = Many("--warn-from", "A product and the version from which it warns that the range ends soon: ks=0.9.0.");
        var until = new Option<string?>("--prerelease-until") { Description = "Until when pre-release versions are licensed (a date)." };
        var expires = new Option<string?>("--expires") { Description = "When the --product ranges end (a date, or seconds since 1970): the exp claim. After it only the --perpetual ranges are licensed." };
        var limits = new Option<string?>("--limits") { Description = "The limits for every product: a JSON object, or a file with one." };
        var limit = Many("--limit", "One limit for every product: NAME=VALUE, the value as JSON (50, true, null, [\"json\",\"ttl\"]) or else text. Repeat it.");
        var productLimit = Many("--product-limit", "One limit for one product: product:NAME=VALUE. Repeat it.");
        var profile = new Option<string?>("--profile") { Description = "A JSON file with claims (products, perpetual, limits, product_limits, warn_from, exp, prerelease_until, company) to start from: the usual licence. The other options are added to it and win." };
        var output = new Option<string?>("--out", "-o") { Description = "Where to write the token (default: the output)." };
        var command = new Command("issue", "Sign a licence")
            { key, kid, company, ProductOption, PerpetualOption, warn, until, expires, limits, limit, productLimit, profile, output };
        Act(command, parse =>
        {
            var o = parse.InvocationConfiguration.Output;
            var e = parse.InvocationConfiguration.Error;
            var claims = parse.GetValue(profile) is { } file ? (JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? throw new FormatException($"{file} is not a JSON object.")) : [];
            if (parse.GetValue(company) is { } name) claims["company"] = name;
            foreach (var pair in parse.GetValue(ProductOption) ?? [])
                Object(claims, "products")[Split(pair, '=', "--product").Name] = Split(pair, '=', "--product").Value;
            foreach (var pair in parse.GetValue(PerpetualOption) ?? [])
                Object(claims, "perpetual")[Split(pair, '=', "--perpetual").Name] = Split(pair, '=', "--perpetual").Value;
            foreach (var pair in parse.GetValue(warn) ?? [])
                Object(claims, "warn_from")[Split(pair, '=', "--warn-from").Name] = Split(pair, '=', "--warn-from").Value;
            if (parse.GetValue(until) is { } date) claims["prerelease_until"] = date;
            if (parse.GetValue(expires) is { } end) claims["exp"] = end;
            if (parse.GetValue(limits) is { } given)
            {
                var text = given.TrimStart().StartsWith('{') ? given : File.ReadAllText(given);
                foreach (var (n, v) in JsonNode.Parse(text) as JsonObject ?? throw new FormatException("--limits is not a JSON object."))
                    Object(claims, "limits")[n] = v?.DeepClone();
            }
            foreach (var pair in parse.GetValue(limit) ?? [])
            {
                var (n, v) = Split(pair, '=', "--limit");
                Object(claims, "limits")[n] = Value(v);
            }
            foreach (var pair in parse.GetValue(productLimit) ?? [])
            {
                var (target, rest) = Split(pair, ':', "--product-limit");
                var (n, v) = Split(rest, '=', "--product-limit");
                Object(Object(claims, "product_limits"), target)[n] = Value(v);
            }
            var problems = TokenIssuer.Problems(claims).ToList();
            if (problems.Count > 0)
            {
                foreach (var problem in problems) e.WriteLine($"bwlic: {problem}.");
                return 2;
            }

            using var privateKey = KeyFiles.ReadPrivate(parse.GetValue(key)!);
            var id = parse.GetValue(kid)!;
            var token = TokenIssuer.Sign(privateKey, id, claims);

            // what the products will do with it, before it is sent to a customer: the signature must be accepted by the public half of this key
            using var publicKey = KeyFiles.ReadPublic(Convert.ToBase64String(privateKey.ExportSubjectPublicKeyInfo()));
            var first = TokenIssuer.Products(claims).First();
            if (LicenceValidator.Validate(token, first, "0.0.0", DateTimeOffset.UtcNow, new LicenceKeys().Add(id, publicKey)).Status.Kind == LicenceKind.Invalid)
            {
                e.WriteLine("bwlic: the token that was made does not verify with the public half of the key.");
                return 2;
            }

            if (parse.GetValue(output) is { } path) File.WriteAllText(path, token + "\n");
            else o.WriteLine(token);
            e.WriteLine($"Licence for {claims["company"]}: {string.Join(", ", Ranges(claims, "products", "").Concat(Ranges(claims, "perpetual", " perpetual")))} (key {id}).");
            return 0;
        });
        return command;
    }

    private static IEnumerable<string> Ranges(JsonObject claims, string name, string suffix)
        => (claims[name] as JsonObject ?? []).Where(p => p.Value is not null).Select(p => $"{p.Key} {p.Value}{suffix}");

    private static JsonObject Object(JsonObject parent, string name)
    {
        if (parent[name] is JsonObject existing) return existing;
        var created = new JsonObject();
        parent[name] = created;
        return created;
    }

    private static (string Name, string Value) Split(string text, char separator, string option)
        => text.IndexOf(separator) is var i and > 0 ? (text[..i], text[(i + 1)..]) : throw new FormatException($"{option} takes a value as name{separator}value, not '{text}'.");

    /// <summary>A limit's value as JSON when it is (50, true, null, a list), else as text.</summary>
    private static JsonNode? Value(string text)
    {
        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return JsonValue.Create(text);
        }
    }

    private static string TokenOf(string tokenOrFile) => (File.Exists(tokenOrFile) ? File.ReadAllText(tokenOrFile) : tokenOrFile).Trim();

    private static Command Inspect()
    {
        var token = new Argument<string>("token") { Description = "The token, or a file with it." };
        var command = new Command("inspect", "Show what a token says, without checking the signature: for looking, not for trusting") { token };
        Act(command, parse =>
        {
            var parts = TokenOf(parse.GetValue(token)!).Split('.');
            if (parts.Length != 3)
            {
                parse.InvocationConfiguration.Error.WriteLine("bwlic: that is not a signed token.");
                return 2;
            }
            var pretty = new JsonSerializerOptions { WriteIndented = true };
            var o = parse.InvocationConfiguration.Output;
            o.WriteLine("header:");
            o.WriteLine(JsonSerializer.Serialize(JsonNode.Parse(TokenIssuer.Decode(parts[0])), pretty));
            o.WriteLine("claims:");
            o.WriteLine(JsonSerializer.Serialize(JsonNode.Parse(TokenIssuer.Decode(parts[1])), pretty));
            o.WriteLine("(the signature is not checked here; use 'check')");
            return 0;
        });
        return command;
    }

    private static Command Check()
    {
        var token = new Argument<string>("token") { Description = "The token, or a file with it." };
        var publicKey = new Option<string>("--public") { Description = "The public key: a PEM file, or the base64 of its SubjectPublicKeyInfo.", Required = true };
        var product = new Option<string>("--product") { Description = "The product to check for.", Required = true };
        var version = new Option<string>("--version") { Description = "The version of the product.", Required = true };
        var command = new Command("check", "What the token grants for a product and a version, as the products decide it: exit code 3 when it is the free tier") { token, publicKey, product, version };
        Act(command, parse =>
        {
            var text = TokenOf(parse.GetValue(token)!);
            var parts = text.Split('.');
            var kid = parts.Length == 3 && JsonNode.Parse(TokenIssuer.Decode(parts[0]))?["kid"]?.GetValue<string>() is { } k ? k : "";
            using var key = KeyFiles.ReadPublic(parse.GetValue(publicKey)!);
            var licence = LicenceValidator.Validate(text, parse.GetValue(product)!, parse.GetValue(version)!, DateTimeOffset.UtcNow, new LicenceKeys().Add(kid, key));
            var o = parse.InvocationConfiguration.Output;
            var s = licence.Status;
            o.WriteLine($"{s.Product} {s.Version}: {s.Kind}" + (s.Company is null ? "" : $" ({s.Company}, {s.Covers})"));
            foreach (var line in s.StartupLines) o.WriteLine(line);
            o.WriteLine($"Limits from {licence.Source}: {licence.Limits.ToJsonString(new JsonSerializerOptions { WriteIndented = false })}");
            return s.IsLicensed ? 0 : 3;
        });
        return command;
    }
}
