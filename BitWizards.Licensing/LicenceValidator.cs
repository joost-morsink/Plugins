using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BitWizards.Licensing;

/// <summary>
/// Reads a licence token and says what it grants for one product at one version. A token is a signed JWS (compact serialisation, ES256) with these claims:
/// <c>company</c>, and optionally <c>products</c> (a version range per product, valid until <c>exp</c>), <c>exp</c> (when that ends), <c>perpetual</c> (a version range per product that does not end),
/// <c>warn_from</c> (a version per product), <c>prerelease_until</c> (a date), <c>limits</c> and <c>product_limits</c> (limits per product). It is signed, not encrypted: the claims are not secret. Pure and offline, and it never throws for a bad token.
/// </summary>
public static class LicenceValidator
{
    public static Licence Validate(string token, string product, string version, DateTimeOffset now, LicenceKeys keys, string? origin = null)
    {
        LicenceStatus Free(LicenceKind kind, string? problem = null, string? company = null, string? range = null)
            => new(kind, product, version) { Problem = problem, Company = company, Range = range, Origin = origin };
        Licence FreeTier(LicenceStatus status) => Licence.FreeBecause(status);

        if (!SemVer.TryParse(version, out var semver))
            return FreeTier(Free(LicenceKind.Invalid, $"the version of {product}, '{version}', is not a semantic version, so it runs as the free tier"));

        JsonDocument payload;
        try
        {
            if (Verify(token, keys) is { } error)
                return FreeTier(Free(LicenceKind.Invalid, $"the licence cannot be used ({error}), so {product} runs as the free tier"));
            payload = JsonDocument.Parse(Base64Url(token.Split('.')[1]));
        }
        catch (Exception ex) when (ex is FormatException or JsonException or CryptographicException or ArgumentException)
        {
            return FreeTier(Free(LicenceKind.Invalid, $"the licence cannot be read ({ex.Message}), so {product} runs as the free tier"));
        }

        using (payload)
        {
            var claims = payload.RootElement;
            if (claims.ValueKind != JsonValueKind.Object)
                return FreeTier(Free(LicenceKind.Invalid, $"the licence has no claims, so {product} runs as the free tier"));
            if (Text(claims, "company") is not { } company)
                return FreeTier(Free(LicenceKind.Invalid, $"the licence has no company, so {product} runs as the free tier"));

            // a claim, or the entry of a product in it, that is absent or null is not there
            string[] names = ["products", "perpetual"];
            var ranges = new VersionRange?[names.Length];
            for (var i = 0; i < names.Length; i++)
            {
                if (!claims.TryGetProperty(names[i], out var map) || map.ValueKind == JsonValueKind.Null) continue;
                if (map.ValueKind != JsonValueKind.Object)
                    return FreeTier(Free(LicenceKind.Invalid, $"{names[i]} in the licence is not an object, so {product} runs as the free tier", company));
                if (!map.TryGetProperty(product, out var entry) || entry.ValueKind == JsonValueKind.Null) continue;
                var text = entry.ValueKind == JsonValueKind.String ? entry.GetString()! : entry.GetRawText();
                if (!VersionRange.TryParse(text, out var parsed))
                    return FreeTier(Free(LicenceKind.Invalid, $"the range '{text}' for {product} in {names[i]} of the licence is not a version range, so it runs as the free tier", company));
                ranges[i] = parsed;
            }

            var terms = new LicenceTerms(ranges[0], ranges[1], Date(claims, "exp"), Date(claims, "prerelease_until"));
            if (terms.Range is null && terms.Perpetual is null)
                return FreeTier(Free(LicenceKind.ProductNotLicensed, $"the licence of {company} does not cover {product}, so it runs as the free tier", company));
            LicenceStatus Found(LicenceKind kind, string? problem = null) => Free(kind, problem, company, terms.Range?.Text) with
            {
                Perpetual = terms.Perpetual?.Text, TermExpires = terms.Range is null ? null : terms.Exp, Terms = terms
            };

            var (coverage, expires) = terms.For(semver, now);
            switch (coverage)
            {
                case Coverage.Outside:
                    var covered = string.Join(" or ", new[] { terms.Range?.Text, terms.Perpetual is { } p ? $"{p} (perpetual)" : null }.Where(t => t is not null));
                    return FreeTier(Found(LicenceKind.OutsideRange,
                        $"{product} {version} is outside the range {covered} that the licence of {company} covers, so it runs as the free tier. Get a licence for this version: see {LimitCheck.LicenceUrl}."));
                case Coverage.Expired:
                    return FreeTier(Found(LicenceKind.Expired, $"the licence of {company} expired on {expires:yyyy-MM-dd}, so {product} {version} runs as the free tier"));
                case Coverage.PreReleaseExpired:
                    return FreeTier(Found(LicenceKind.PreReleaseExpired,
                        $"pre-release versions are licensed until {expires:yyyy-MM-dd}, so {product} {version} runs as the free tier"));
            }

            // the range that the warnings name: that of products while it holds the version, since it is the one that a newer version would come from
            var range = terms.Range is { } term && term.Contains(semver) && !(now > terms.Exp) ? term : terms.Perpetual!;
            string? warning = null;
            if (semver.IsPreRelease && terms.For(semver.Release, now).Coverage is Coverage.Outside or Coverage.Expired)
                warning = $"{product} {version} is a pre-release of {semver.Release}, which the licence of {company} does not cover: the release needs a new licence.";
            else if (claims.TryGetProperty("warn_from", out var warn) && warn.ValueKind == JsonValueKind.Object
                     && Text(warn, product) is { } from && SemVer.TryParse(from, out var warnFrom) && semver >= warnFrom)
                warning = $"{product} {version} is near the end of the range {range} of the licence of {company}: the next major version needs a new licence.";

            // the limits of the token for this product: the shared ones, with those for the product on top (what is not named stays what the product's class has)
            var merged = Object(claims, "limits") is { } shared ? JsonNode.Parse(shared.GetRawText())!.AsObject() : [];
            if (Object(claims, "product_limits") is { } perProduct && Object(perProduct, product) is { } own)
                foreach (var property in own.EnumerateObject())
                    merged[property.Name] = JsonNode.Parse(property.Value.GetRawText());

            return new Licence(Found(LicenceKind.Licensed) with { Warning = warning, Expires = expires }, $"the licence of {company}", merged);
        }
    }

    /// <summary>The reason a token does not verify, or <c>null</c> when it does.</summary>
    private static string? Verify(string token, LicenceKeys keys)
    {
        var parts = token.Split('.');
        if (parts.Length != 3) return "it is not a signed token";
        using var header = JsonDocument.Parse(Base64Url(parts[0]));
        // only ES256 is accepted: not "none", and not a symmetric algorithm that the public key would then be the secret of
        if (Text(header.RootElement, "alg") != "ES256") return "the algorithm is not ES256";
        if (Text(header.RootElement, "kid") is not { } kid) return "it names no key";
        if (keys.Find(kid) is not { } key) return $"the key '{kid}' is not known to this version";
        var valid = key.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), Base64Url(parts[2]), HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return valid ? null : "the signature is not valid";
    }

    private static byte[] Base64Url(string text)
    {
        var s = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    private static JsonElement? Object(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : null;

    private static string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // a date as text (ISO 8601) or as seconds since 1970, as JWT dates are
    private static DateTimeOffset? Date(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var seconds)) return DateTimeOffset.FromUnixTimeSeconds(seconds);
        return value.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(value.GetString(), null, System.Globalization.DateTimeStyles.AssumeUniversal, out var date) ? date : null;
    }
}
