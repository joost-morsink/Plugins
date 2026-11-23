using System.Security.Cryptography;

namespace BitWizards.Licensing;

/// <summary>
/// The public keys that licences are checked against, by key id (<c>kid</c>): a rotation adds a key, and licences of the old key keep working until it is removed.
/// </summary>
public sealed class LicenceKeys
{
    private readonly Dictionary<string, ECDsa> _keys = new(StringComparer.Ordinal);

    /// <summary>
    /// The keys that ship in the product: the public halves of the keys of the issuer, as base64 of a SubjectPublicKeyInfo (P-256).
    /// <b>There is no production key yet</b>: until the issuer makes one and it is added here, no licence is valid and everything is the free tier.
    /// </summary>
    public static LicenceKeys Embedded { get; } = FromSubjectPublicKeyInfo(new Dictionary<string, string>());

    public static LicenceKeys FromSubjectPublicKeyInfo(IReadOnlyDictionary<string, string> keys)
    {
        var result = new LicenceKeys();
        foreach (var (id, base64) in keys)
        {
            var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(base64), out _);
            result._keys[id] = key;
        }
        return result;
    }

    public LicenceKeys Add(string id, ECDsa publicKey)
    {
        _keys[id] = publicKey;
        return this;
    }

    internal ECDsa? Find(string id) => _keys.GetValueOrDefault(id);
}
