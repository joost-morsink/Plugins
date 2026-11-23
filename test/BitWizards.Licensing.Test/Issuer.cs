using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BitWizards.Licensing.Test;

/// <summary>
/// Signs tokens with a key pair that only exists for the tests. The signing side is **not** in the package: the private key of the issuer
/// never enters a repository (design: the issuing tool is a private tool of its own).
/// </summary>
internal sealed class Issuer
{
    public Issuer(string kid = "test-1")
    {
        Kid = kid;
        Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    }

    public string Kid { get; }
    public ECDsa Key { get; }

    public LicenceKeys Keys => new LicenceKeys().Add(Kid, Key);

    public string Token(object claims, string alg = "ES256", string? kid = "") => Sign(JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["alg"] = alg, ["typ"] = "JWT", ["kid"] = kid == "" ? Kid : kid
    }.Where(p => p.Value is not null).ToDictionary()), JsonSerializer.Serialize(claims));

    public string Sign(string header, string payload)
    {
        var signingInput = Encode(header) + "." + Encode(payload);
        var signature = Key.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return signingInput + "." + Encode(signature);
    }

    private static string Encode(string text) => Encode(Encoding.UTF8.GetBytes(text));
    private static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
