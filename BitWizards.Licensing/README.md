# BitWizards.Licensing

The licence of the tools of Bit Wizards (`ks`, `asma`, `giki`, Giki.Web), and the named limits that their code checks.

- `Entitlements.Free` is the free tier and needs no setup: code that is not given a licence is the free tier. Code asks `entitlements.Pages.Require(count)` (throws `LimitExceededException`) or `.Check(count)` (returns a `LimitExceeded` or `null`); tools turn that into an error and exit code 4.
- `Licences.Load(new LicenceSearch("ks", version))` finds and reads the licence: the file that was asked for, a token from a configuration, `BITWIZARDS_LICENCE` (the token) or `BITWIZARDS_LICENCE_FILE`, `licence.jwt` in the folder of the user (`~/.config/bitwizards`, `%APPDATA%\bitwizards`), and next to the tool. No licence, or a licence that cannot be used, is the free tier.
- The licence is a **signed** (ES256) token: `company`, `products` (a version range per product, such as `[0.1.0, 1)`), and optionally `warn_from`, `prerelease_until`, `limits` and `product_limits`. A limit that the token names replaces the free-tier value (`null` is unlimited); a limit that it does not name stays at the free-tier value. Versions are ordered as in semver, so a pre-release is inside the range of the release it leads up to.
- The public keys are embedded (`LicenceKeys.Embedded`); a rotation adds a key id.

The design: `analysis/licence-hook.md` in the Roadmap repository.
