# Issue #2420: Provider brand icons

## Problem

The translation provider picker drew a generic Lucide glyph for every service: a cloud for Google
Cloud Translation, the same language glyph for both DeepL plans, and a grid for Microsoft
Translator. Nothing on screen identified the provider beyond its name.

## Audit

Per-provider icon surfaces across the app and first-party plugins:

| Surface | Current icon | Outcome |
| --- | --- | --- |
| Translation provider picker (GenDesc/Translation plugin) | Generic Lucide glyphs | Replaced with brand artwork |
| AI translation targets in the same picker | Lucide `Bot` | Unchanged: target ids are chosen by external AI plugins, so the host cannot map them to an owned brand |
| Internet source protocol picker (Add To List) | Lucide protocol glyphs | Unchanged: the entries are protocols (FTP, SFTP, SMB, WebDAV), not service brands |
| Account connectors (Add To List, Microsoft 365/JetBrains) | Text only | Unchanged: the capability exposes no icon slot |
| Metadata sources (IMDb, AniDB, Wikipedia, ...) | Plugin ICO | Unchanged: shown through the plugin list, not per-service |
| Plugin list and marketplace | Publisher ICO, Lucide or extension key | Unchanged |

The translation picker is the only per-provider icon surface in this repository. AI provider
pickers live in the separate AI plugin repositories.

## Artwork source

[Lobe Icons](https://github.com/lobehub/lobe-icons) provides static SVGs for DeepL, Google Cloud and
Microsoft with plain `path`/solid-fill geometry that Avalonia can render without an SVG package.

- Pinned commit: `5034719d101444e1e5931831bdc1a858c9111f8a`.
- Files: `googlecloud-color.svg`, `deepl-color.svg`, `microsoft-color.svg`, stored verbatim as
  `src/SkyCD.UI/Icons/Brands/{googlecloud,deepl,microsoft}.svg`.
- Repository license: MIT, which passes the Trivy gate in `docs/legal/dependency-policy.md`.
- The artwork is a trademark of its owner. It is used only to identify the corresponding service;
  the notice states that this does not imply endorsement.

The Azure wordmark artwork was rejected because it relies on gradients; `microsoft-color.svg` is the
provider's own four-square mark and renders with flat fills. DeepL Free and Pro deliberately share
the DeepL mark because they are plans of one provider; their labels distinguish them.

### NuGet alternatives

There is no official Lobe Icons NuGet package: NuGet search returns no LobeHub or Lobe Icons
package (the `lobe.*` hits are an unrelated ML project). Lobe Icons ships as npm packages and static
SVGs, so the three needed SVGs are vendored instead.

`IconPacks.Avalonia.SimpleIcons` 2.0.0 (MIT, same IconPacks family as Lucide) was the closest
existing package. It was rejected:

- It has `DeepL` and `GoogleCloud`, but Simple Icons no longer carries the Microsoft mark, so it
  cannot cover Microsoft Translator at all.
- Completing the set with another pack (for example FontAwesome for Microsoft) would mix artwork
  styles and licenses for three icons.
- Its icons are single-color Simple Icons glyphs, not the Lobe artwork the issue asks to evaluate.

Publishing a separate `SkyCD.Resource.Icons.*` package (the pattern used for LLM provider artwork)
was also rejected as unnecessary overhead for three assets.

## Implementation

`SkyCD.UI.Icons.ProviderBrandIcons` embeds the SVGs and converts them through the same flat-geometry
approach as the Twemoji pipeline:

- The asset name (without the folder and `.svg`) is the brand id, discovered from the assembly
  manifest, so adding a file is the only step needed to add a brand.
- Colors come from the artwork, not a theme brush, so the icons read on both themes; the transparent
  canvas keeps their relative size at the picker's `SkyIconSize` (16 px).
- Unknown ids, unreadable XML, unsupported elements, or non-solid fills return `null` instead of
  throwing. `TranslationBackend` keeps its Lucide glyph, and the picker renders that as the fallback.
- `TranslationBackend` maps `google` to `googlecloud`, both DeepL plans to `deepl`, and `azure` to
  `microsoft`; plugin-supplied AI targets keep the neutral `Bot` glyph.

## Tests

- `tests/SkyCD.UI.Tests/ProviderBrandIconsTests.cs` renders every bundled asset, checks the brand
  colors are solid fills, and covers the unknown/empty fallback and case-insensitive lookup.
- `tests/SkyCD.Plugin.Feature.GenDesc.Tests/TranslationBackendBrandTests.cs` locks the provider to
  brand mapping and the AI fallback.

## Attribution

`src/SkyCD.App/THIRD-PARTY-NOTICES.txt` records the pinned source, the MIT license and the trademark
statement.
