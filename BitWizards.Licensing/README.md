# BitWizards.Licensing

The licence of the tools of Bit Wizards (`ks`, `asma`, `giki`, Giki.Web): a signed token that says which versions of which products are licensed and which limits apply, and the checks that a product's code makes against it.

## In a product

Each product has **its own limits class**: a class with a public parameterless constructor whose property initialisers are the **free tier**.

```csharp
public sealed class GikiLimits : ProductLimits
{
    [JsonPropertyName("MAXIMUM_NUMBER_OF_PAGES")] public long? MaximumNumberOfPages { get; init; } = 50;   // null: unlimited
    public long? MaximumNumberOfImports { get; init; } = 0;
    public bool Export { get; init; }
    public string[]? ReportFormats { get; init; } = ["json"];                                             // null: all
}
```

The licence names what it lifts, in JSON, and what it does not name stays what the class has. `Licence.ReadLimits<GikiLimits>()` gives the class (System.Text.Json, so attributes, enums and nesting work; names compare without regard to case) and the notes for what did not fit (an unknown name, a value of the wrong kind: a newer licence must still work on an older product). Check through `limits.Count`, `limits.Enabled` and `limits.OneOf` (the limits class derives from `ProductLimits`, which holds its licence; the lambda selects the limit, so its name and value come from the same property), which make the same messages everywhere (the limit's name, the number, how to get a licence) and return a `LimitExceeded` or `null`; tools turn it into an error and exit code 4.

```csharp
var licence = Licences.Load(new LicenceSearch("giki", Licences.VersionOf(typeof(Program).Assembly)));
var limits = licence.ReadLimits<GikiLimits>().Value;
limits.Count(l => l.MaximumNumberOfPages, pages.Count).OrThrow();
```

A tool on BitWizards.Plugins sets `PluginHostOptions.LimitsType`, and the host does this at startup and registers the class (see its README). Code that is not given a licence uses `Licence.Free`: the free tier, with no setup (libraries, tests, a language server).

## The licence

- `Licences.Load` looks in this order, the first that is given wins (an invalid licence is a status, it does not fall through): the file that was asked for (`--licence`), a token from a configuration, `BITWIZARDS_LICENCE` (the token) or `BITWIZARDS_LICENCE_FILE`, `licence.jwt` in the folder of the user (`~/.config/bitwizards` (or `$XDG_CONFIG_HOME/bitwizards`) on Linux and macOS, `%APPDATA%\bitwizards` on Windows), and next to the tool. Never the project or the repository. No licence, or one that cannot be used, is the free tier and never stops the tool.
- The token is a **signed** (ES256) JWS, not encrypted: the claims are not secret. Claims: `company`, and all optional: `products` (a version range per product: `{ "ks": "[0.1.0, 1)" }`, valid until `exp`), `exp` (when that ends: a date, or seconds since 1970; without it the ranges do not end), `perpetual` (a version range per product that is always valid, whatever `exp` says; absent or `null`: no perpetual licence), `warn_from` (a version per product from which a warning shows), `prerelease_until` (a date; it binds pre-releases in perpetual ranges too), `limits` (for every product) and `product_limits` (for one, on top).
- Versions are ordered as in semver, so a pre-release is inside the range of the release it leads up to (`1.0.0-preview` is inside `[0.1.0, 1)`); a pre-release of the next major warns. A version that is not semver is the free tier.
- The library holds **no** public key: each product that checks licences ships its own (`PluginHostOptions.LicenceKeys`, by key id so a key can rotate). A product without keys has no valid token, so everything is the free tier.

## Issuing: `bwlic`

`BitWizards.Licensing.Tool` is the issuing side (not a package; it holds no key):

```
bwlic keys new --kid prod-2026 --out <folder>      # a key pair; the private key (mode 600) goes to a vault, never to a repository;
                                                         # prints the line for the key list of each product
bwlic issue --key <private.pem> --kid prod-2026 --company "Acme" \
    --product 'ks=[0.1.0,1)' --product 'giki=[0.1.0,1)' --perpetual 'ks=[0.1.0,0.5)' --warn-from ks=0.9.0 --expires 2027-12-31 \
    --limit MAXIMUM_NUMBER_OF_PAGES=5000 --limit export=true --limit MaximumNumberOfImports=null \
    --product-limit giki:MAXIMUM_NUMBER_OF_PAGES=9000 --out acme.jwt
bwlic issue ... --profile usual.json                # the usual licence as a JSON file of claims; the options win over it
bwlic inspect acme.jwt                              # what the token says (the signature is not checked)
bwlic check acme.jwt --public prod-2026.public.pem --product ks --version 0.12.0   # as the products decide; exit code 3 for the free tier
```

`--limit` takes the value as JSON (`50`, `true`, `null`, `["json","ttl"]`) or else as text; `--limits` takes a JSON object or a file. Claims that nothing would accept (a range that is none, a product in `--warn-from` that the licence does not cover, no product in `--product` or `--perpetual` at all) are refused before they are signed, and the token is checked against the public half of the key before it is written. Exit codes: 0, 2 not carried out, 3 for `check` when it is the free tier.

The design: `analysis/licence-hook.md` in the Roadmap repository.
