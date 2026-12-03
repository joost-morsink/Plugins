using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BitWizards.Licensing;

/// <summary>
/// Reads a licence token and says what it grants for one product at one version. A token is a signed JWS (compact serialisation, ES256) with these claims:
/// <c>company</c>, <c>products</c> (a version range per product), and optionally <c>exp</c> (when the licence ends), <c>warn_from</c> (a version per product), <c>prerelease_until</c> (a date),
/// <c>limits</c> and <c>product_limits</c> (limits per product). It is signed, not encrypted: the claims are not secret. Pure and offline, and it never throws for a bad token.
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
            var company = Text(claims, "company");
            if (company is null || !claims.TryGetProperty("products", out var products) || products.ValueKind != JsonValueKind.Object)
                return FreeTier(Free(LicenceKind.Invalid, $"the licence has no company or no products, so {product} runs as the free tier"));

            if (Text(products, product) is not { } rangeText)
                return FreeTier(Free(LicenceKind.ProductNotLicensed, $"the licence of {company} does not cover {product}, so it runs as the free tier", company));
            if (!VersionRange.TryParse(rangeText, out var range))
                return FreeTier(Free(LicenceKind.Invalid, $"the range '{rangeText}' for {product} in the licence is not a version range, so it runs as the free tier", company));
            if (!range.Contains(semver))
                return FreeTier(Free(LicenceKind.OutsideRange,
                    $"{product} {version} is outside the range {range} that the licence of {company} covers, so it runs as the free tier. Get a licence for this version: see {LimitCheck.LicenceUrl}.",
                    company, rangeText));

            var expires = Date(claims, "exp");
            if (expires is { } exp && now > exp)
                return FreeTier(Free(LicenceKind.Expired, $"the licence of {company} expired on {exp:yyyy-MM-dd}, so {product} runs as the free tier", company, rangeText));
            if (semver.IsPreRelease && Date(claims, "prerelease_until") is { } until)
            {
                if (now > until)
                    return FreeTier(Free(LicenceKind.PreReleaseExpired,
                        $"pre-release versions are licensed until {until:yyyy-MM-dd}, so {product} {version} runs as the free tier", company, rangeText));
                if (expires is not { } earlier || until < earlier) expires = until;
            }

            string? warning = null;
            if (semver.IsPreRelease && !range.Contains(semver.Release))
                warning = $"{product} {version} is a pre-release of {semver.Release}, which is outside the range {range} of the licence of {company}: the release needs a new licence.";
            else if (claims.TryGetProperty("warn_from", out var warn) && warn.ValueKind == JsonValueKind.Object
                     && Text(warn, product) is { } from && SemVer.TryParse(from, out var warnFrom) && semver >= warnFrom)
                warning = $"{product} {version} is near the end of the range {range} of the licence of {company}: the next major version needs a new licence.";

            // the limits of the token for this product: the shared ones, with those for the product on top (what is not named stays what the product's class has)
            var merged = Object(claims, "limits") is { } shared ? JsonNode.Parse(shared.GetRawText())!.AsObject() : [];
            if (Object(claims, "product_limits") is { } perProduct && Object(perProduct, product) is { } own)
                foreach (var property in own.EnumerateObject())
                    merged[property.Name] = JsonNode.Parse(property.Value.GetRawText());

            return new Licence(new LicenceStatus(LicenceKind.Licensed, product, version)
            {
                Company = company, Range = rangeText, Origin = origin, Warning = warning, Expires = expires
            }, $"the licence of {company}", merged);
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
