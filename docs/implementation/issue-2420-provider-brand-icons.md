# Issue #2420: Provider brand icons

> Historical implementation. Translation providers now own their brand artwork in their standalone plugins. See [issue #3321](https://github.com/SkyCD/SkyCD/issues/3321).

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

The artwork comes from the SkyCD-owned `SkyCD.Resource.Icons.Lobe` 6.21.0 package, which embeds the
complete [Lobe Icons](https://github.com/lobehub/lobe-icons) static collection for offline .NET use.
The package is resolved from [NuGet.org](https://www.nuget.org/packages/SkyCD.Resource.Icons.Lobe) and exposes
`LobeIcons.Open(key)` plus `LobeIcons.Keys`.

- Package source: https://github.com/SkyCD/SkyCD.Resource.Icons.Lobe (tag `v6.21.0`, commit
  `b7ea73ba6842b1b83da0018dfdc94c14d70e48d8`). The package version mirrors the synced upstream
  release, here Lobe Icons `4ebfe28613454d2b6e71f7d40c44286d6624a155`.
- Upstream artwork: https://github.com/lobehub/lobe-icons, MIT, with the upstream license shipped in
  the package under `licenses/lobe-icons/LICENSE`.
- Keys used: `svg/googlecloud-color.svg`, `svg/google-color.svg` (the unofficial Google Translate
  entry), `svg/deepl-color.svg`, and `svg/microsoft-color.svg`. DeepL also uses its monochrome
  `svg/deepl.svg` on dark surfaces.
- MIT passes the Trivy gate in `docs/legal/dependency-policy.md`.
- The artwork is a trademark of its owner. It is used only to identify the corresponding service;
  the notice states that this does not imply endorsement.

The Azure wordmark artwork was rejected because it relies on gradients; `microsoft-color.svg` is the
provider's own four-square mark and renders with flat fills. DeepL Free and Pro deliberately share
the DeepL mark because they are plans of one provider; their labels distinguish them.

### Theme variants

The DeepL color mark is dark navy (`#0F2B46`), so it nearly disappears on a dark background.
`ProviderBrandIcons.TryCreate(brand, darkTheme)` therefore swaps DeepL for its Lobe monochrome mark
and tints the inherited `currentColor` fill to `#F4F4F4`. Google Cloud and Microsoft keep their
brand colors on both themes. `ProviderBrandIcon` (an `Image` control) resolves the drawing for the
active theme and reloads it on `ActualThemeVariantChanged`, so switching the app theme updates
icons already on screen.

### Package selection

`IconPacks.Avalonia.SimpleIcons` 2.0.0 (MIT, same IconPacks family as Lucide) was the closest
third-party package. It was rejected:

- It has `DeepL` and `GoogleCloud`, but Simple Icons no longer carries the Microsoft mark, so it
  cannot cover Microsoft Translator at all.
- Completing the set with another pack (for example FontAwesome for Microsoft) would mix artwork
  styles and licenses for three icons.
- Its icons are single-color Simple Icons glyphs, not the Lobe artwork the issue asks to evaluate.

`SkyCD.Resource.Icons.Lobe` covers all three brands from one source and keeps the artwork out of this
repository.

## Implementation

`SkyCD.UI.Icons.ProviderBrandIcons` opens the package streams and converts them through the same
flat-geometry approach as the Twemoji pipeline:

- A small brand-to-key map (`google` → `google-color.svg`, `googlecloud` →
  `googlecloud-color.svg`, `deepl` → `deepl-color.svg` plus `deepl.svg` for dark themes, `microsoft`
  → `microsoft-color.svg`) keeps the picker independent of the package key layout.
- Colors come from the artwork, not a theme brush, so the icons read on both themes; the transparent
  canvas keeps their relative size at the picker's `SkyIconSize` (16 px).
- Inherited `fill`/`fill-rule` from the root `<svg>` is honored, which is how the monochrome marks
  declare `currentColor`.
- Unknown ids, a missing package key, unreadable XML, unsupported elements, or non-solid fills return
  `null` instead of throwing. `TranslationBackend` keeps its Lucide glyph, and the picker renders
  that as the fallback.
- `TranslationBackend` maps `google` to `googlecloud`, the unofficial Google Translate entry to
  `google`, both DeepL plans to `deepl`, and `azure` to `microsoft`; plugin-supplied AI targets keep
  the neutral `Bot` glyph.

## Tests

- `tests/SkyCD.UI.Tests/ProviderBrandIconsTests.cs` renders every mapped brand, checks the brand
  colors are solid fills, verifies the dark-theme monochrome swap and theme-change reload, and covers
  the unknown/empty fallback and case-insensitive lookup.
- `tests/SkyCD.Plugin.Feature.GenDesc.Tests/TranslationBackendBrandTests.cs` locks the provider to
  brand mapping and the AI fallback.

## Attribution

The app ships the package notice and MIT license under
`src/SkyCD.App/third-party-licenses/SkyCD.Resource.Icons.LlmBackends/`.
The accompanying artwork notices are in separate folders by upstream project.
