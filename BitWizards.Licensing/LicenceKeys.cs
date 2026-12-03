using System.Security.Cryptography;

namespace BitWizards.Licensing;

/// <summary>
/// The public keys that licences are checked against, by key id (<c>kid</c>): a rotation adds a key, and licences of the old key keep working until it is removed.
/// The library holds none: each product that checks licences ships its own (<c>PluginHostOptions.LicenceKeys</c>), as base64 of a SubjectPublicKeyInfo (P-256).
/// </summary>
public sealed class LicenceKeys
{
    private readonly Dictionary<string, ECDsa> _keys = new(StringComparer.Ordinal);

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
