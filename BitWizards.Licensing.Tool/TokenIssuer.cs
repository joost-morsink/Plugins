using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BitWizards.Licensing.Tool;

/// <summary>Signs licence tokens (JWS, ES256) and makes the key pairs to sign them with.</summary>
internal static class TokenIssuer
{
    public static ECDsa NewKey() => ECDsa.Create(ECCurve.NamedCurves.nistP256);

    /// <summary>A compact JWS: <c>{"alg":"ES256","typ":"JWT","kid":...}.claims.signature</c>, the signature as the fixed-width r||s that JWS asks for.</summary>
    public static string Sign(ECDsa key, string kid, JsonObject claims)
    {
        var header = new JsonObject { ["alg"] = "ES256", ["typ"] = "JWT", ["kid"] = kid };
        var input = Encode(header.ToJsonString()) + "." + Encode(claims.ToJsonString());
        var signature = key.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return input + "." + Convert.ToBase64String(signature).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static string Encode(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Decode(string text)
    {
        var s = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    /// <summary>The products that the claims give a range, in <c>products</c> or in <c>perpetual</c>.</summary>
    public static IEnumerable<string> Products(JsonObject claims)
        => new[] { "products", "perpetual" }.SelectMany(name => claims[name] as JsonObject ?? []).Where(p => p.Value is not null).Select(p => p.Key).Distinct();

    /// <summary>The problems with claims that would make a licence that nothing accepts: a licence with a range that is not one is caught here and not at the customer.</summary>
    public static IEnumerable<string> Problems(JsonObject claims)
    {
        if (claims["company"] is not JsonValue company || company.GetValueKind() != JsonValueKind.String || string.IsNullOrWhiteSpace(company.GetValue<string>()))
            yield return "the licence needs a company";
        foreach (var name in new[] { "products", "perpetual" })
        {
            if (claims[name] is null) continue;
            if (claims[name] is not JsonObject map)
            {
                yield return $"{name} is an object with a version range per product";
                continue;
            }
            foreach (var (product, range) in map)
                if (range is not null && (range is not JsonValue v || v.GetValueKind() != JsonValueKind.String || !VersionRange.TryParse(v.GetValue<string>(), out _)))
                    yield return $"the range of {product} in {name} is not a version range such as [0.1.0,1)";
        }
        var products = Products(claims).ToHashSet();
        if (products.Count == 0)
            yield return "the licence needs at least one product, such as --product ks=[0.1.0,1) or --perpetual ks=[0.1.0,1)";
        if (claims["warn_from"] is JsonObject warn)
            foreach (var (product, version) in warn)
            {
                if (!products.Contains(product)) yield return $"warn_from names {product}, which the licence does not cover";
                if (version is not JsonValue w || w.GetValueKind() != JsonValueKind.String || !SemVer.TryParse(w.GetValue<string>(), out _))
                    yield return $"the warn_from version of {product} is not a version";
            }
        else if (claims.ContainsKey("warn_from"))
            yield return "warn_from is an object with a version per product";
        if (claims["prerelease_until"] is { } until && !(until is JsonValue u && (u.GetValueKind() == JsonValueKind.Number
                || u.GetValueKind() == JsonValueKind.String && DateTimeOffset.TryParse(u.GetValue<string>(), out _))))
            yield return "prerelease_until is a date";
        if (claims["exp"] is { } exp && !(exp is JsonValue e && (e.GetValueKind() == JsonValueKind.Number
                || e.GetValueKind() == JsonValueKind.String && DateTimeOffset.TryParse(e.GetValue<string>(), out _))))
            yield return "exp is a date";
        if (claims.ContainsKey("limits") && claims["limits"] is not JsonObject)
            yield return "limits is an object";
        if (claims["product_limits"] is JsonObject perProduct)
            foreach (var (product, limits) in perProduct)
            {
                if (!products.Contains(product)) yield return $"product_limits names {product}, which the licence does not cover";
                if (limits is not JsonObject) yield return $"the limits of {product} are an object";
            }
        else if (claims.ContainsKey("product_limits"))
            yield return "product_limits is an object with an object of limits per product";
    }
}

internal static class KeyFiles
{
    /// <summary>A key id is a file name too: letters, digits, <c>-</c>, <c>_</c> and <c>.</c>.</summary>
    public static bool IsKeyId(string kid) => kid.Length > 0 && kid.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') && !kid.StartsWith('.');

    /// <summary>Writes the pair as <c>&lt;kid&gt;.private.pem</c> (readable by the user only) and <c>&lt;kid&gt;.public.pem</c>; never over a file that is there.</summary>
    public static (string Private, string Public, string Embedded) Generate(string kid, string directory)
    {
        Directory.CreateDirectory(directory);
        var privatePath = Path.Combine(directory, kid + ".private.pem");
        var publicPath = Path.Combine(directory, kid + ".public.pem");
        if (File.Exists(privatePath) || File.Exists(publicPath))
            throw new IOException($"{(File.Exists(privatePath) ? privatePath : publicPath)} is there already; a key is never written over.");
        using var key = TokenIssuer.NewKey();
        using (var stream = new FileStream(privatePath, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None }))
        {
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(privatePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            stream.Write(Encoding.ASCII.GetBytes(key.ExportPkcs8PrivateKeyPem() + "\n"));
        }
        File.WriteAllText(publicPath, key.ExportSubjectPublicKeyInfoPem() + "\n");
        return (privatePath, publicPath, Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
    }

    public static ECDsa ReadPrivate(string path)
    {
        var key = ECDsa.Create();
        key.ImportFromPem(File.ReadAllText(path));
        return key;
    }

    /// <summary>A public key as a PEM file, or as the base64 of a SubjectPublicKeyInfo (what <c>LicenceKeys</c> takes), in a file or as the text itself.</summary>
    public static ECDsa ReadPublic(string pathOrText)
    {
        var text = File.Exists(pathOrText) ? File.ReadAllText(pathOrText) : pathOrText;
        var key = ECDsa.Create();
        if (text.Contains("-----BEGIN")) key.ImportFromPem(text);
        else key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(text.Trim()), out _);
        return key;
    }
}
