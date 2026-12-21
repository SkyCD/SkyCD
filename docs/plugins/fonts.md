# Font metadata and preview plugin

Implements #731 on the capability contracts from `docs/plugins/media-capabilities.md` and #438
(`docs/plugins/image.md`).

Assembly: [SkyCD.Plugin.Metadata.Fonts](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Fonts) → plugin id `SkyCD.Plugin.Fonts`.
Source and tests live in that standalone repository: `src/SkyCD.Plugin.Metadata.Fonts/`,
`tests/SkyCD.Plugin.Metadata.Fonts.Tests/` and `tests/SkyCD.Plugin.Metadata.Fonts.Ui.Tests/`.

## What it provides

Three independently discovered capabilities in one assembly:

| Capability | Type | Source ID / configuration ID |
|---|---|---|
| Font name, version and copyright | `FontMetadataPlugin : IMetadataGathererCapability` | `skycd.font.metadata` |
| Bounded preview image rendered with the font's glyphs | `FontPreviewPlugin : IMetadataGathererCapability` | `skycd.font.preview` |
| Configuration surface | `FontConfigurationPlugin : IPluginConfigurationCapability` | `fonts.settings` |

The two gatherers use `GatherAsync` with `MetadataGatheringInput` and write into the supplied
property dictionary. The preview gatherer publishes PNG bytes under `KnownPropertyKeys.Thumbnail`;
unsupported or unreadable inputs return `MetadataGatheringResult.Skip` without a thumbnail.

Both extraction capabilities also implement `IPluginSettingsConsumer<TSettings>`, so a saved option applies to the next
indexing pass without a restart. Discovery uses assembly metadata and implemented capability types only —
there is no `plugin.json`.

Default extensions are `.ttf`, `.ttc`, `.otf` and `.otc`, with matching font MIME types. The user can add or
replace extensions in the configuration surface.

**Nothing is extracted to disk and no font file is modified.** The metadata gatherer reads the sfnt directory
and the `name` table from `MetadataGatheringInput.Stream` and skips a non-seekable stream. The preview gatherer
reads the font into memory only when its length is positive and within `FontPluginOptions.MaxFontBytes` (8 MiB).

## Metadata schema

| Key | Type | Meaning |
|---|---|---|
| `Family` | Text | Typographic family (name ID 16), falling back to family (name ID 1) |
| `Subfamily` | Text | Typographic subfamily (name ID 17), falling back to subfamily (name ID 2) |
| `FullName` | Text | Full font name (name ID 4) |
| `PostScriptName` | Text | PostScript name (name ID 6) |
| `Version` | Text | Version string (name ID 5) |
| `Copyright` | Text | Copyright notice (name ID 0) |
| `FaceCount` | Integer | Number of faces in a `.ttc`/`.otc` collection; omitted for a single face |

A field the name table does not carry is **omitted**, never published as an empty string, so "unknown"
stays distinguishable from "none". For a collection, the first readable face is published together with the
face count.

Name records are preferred in this order: Windows Unicode English (`3/1/0x0409`), any Windows or Unicode
record, then Macintosh records. Unicode records are decoded as UTF-16BE; Macintosh records as single-byte
text. Values are trimmed, NUL-padded remnants removed and capped at 512 characters.

## Preview handling

The preview is rendered at index time with SkiaSharp using the font's own glyphs:

- Text comes from the `previewText` setting; line breaks are kept and at most six lines are drawn.
- The text size comes from `previewSize`, clamped to 8–200 pixels; the reference default is 60.
- The canvas is sized to the measured text and clamped to 1600 × 1200 pixels, then checked against the
  aggregate pixel bound before any bitmap is allocated.
- The image is encoded as PNG and stored with the rest of the index-time media results.

The shell shape and bounds are enforced by the host: a preview above the artifact byte limit, an
undecodable glyph set and an unreadable font all produce the explicit "no preview" state. Metadata
extraction is never affected by a preview failure.

### Previews per folder

`previewLimitPerFolder` caps how many previews are generated for fonts that share a folder (zero means no
limit). The host passes an opaque, SHA-256-derived group token for the containing catalog folder in
`MetadataGatheringInput.GroupKey`; the plugin counts generated previews per token, keeps the counter bounded
and resets it when the relevant settings change. The real folder identifier never reaches the plugin.

## Settings

Enable the plugin to show **Options → Metadata → Fonts and Previews**. Its embedded draft survives navigation;
Options Save persists and applies it, while Cancel/close leaves stored settings unchanged.
See [SDK configuration contracts](sdk-contracts.md#embedded-options-configuration-v3-migration-828).

Persisted by the host's plugin configuration store under the plugin id:

| Key | Values | Default |
|---|---|---|
| `collectionEnabled` | `true`/`false` | `true` |
| `previewsEnabled` | `true`/`false` | `false` |
| `previewText` | Sample text, up to 200 characters | `The quick brown fox jumps over the lazy dog` |
| `previewSize` | 8–200 pixels | `60` |
| `previewLimitPerFolder` | 0–1000, `0` = unlimited | `0` |
| `extensions` | `;`-separated list, with or without the dot | `.ttf;.ttc;.otf;.otc` |

Every value is normalized on read: unreadable booleans and numbers fall back to the documented default,
numbers are clamped into range, blank preview text falls back to the sample, and extensions gain a leading
dot, lose duplicates and invalid entries and are capped at 32. Disabling collection claims no extensions at
all, so neither capability runs. Because the settings participate in the provider identity, changing an
option makes earlier cached results stale and a rescan re-extracts with the new options.

## Failure handling

| Input | Result |
|---|---|
| File shorter than an sfnt header | No values, no preview |
| Unknown sfnt version or `ttcf` collection with no readable face | No values, no preview |
| `numTables` above 512 or a truncated table directory | No values, no preview |
| Name table above 1 MB, truncated or with an unsupported format | No values, no preview |
| Name records pointing outside the table | Offending records skipped, remaining records still used |
| Glyphs that SkiaSharp cannot decode | Metadata still published, no preview |
| Font above 8 MB | Metadata still published up to the host budget, no preview |

## Dependency and license evaluation

| Package | License | Purpose | Policy |
|---|---|---|---|
| `SkiaSharp` 3.119.4 + native assets | MIT | Renders the preview with the font's own glyphs | Allowed |
| `Avalonia` 12.1.6 + `Avalonia.Desktop` | MIT | Configuration surface only | Allowed |

`SkiaSharp` is already a direct dependency of `SkyCD.Plugin.Metadata.Image`, `SkyCD.Plugin.Metadata.Rtf`, `SkyCD.Plugin.Metadata.Pdf`
and `SkyCD.Plugin.Metadata.EComic`, and Avalonia is the application UI framework. No new transitive dependency is
introduced, and every package passes the Trivy license gate in `docs/legal/dependency-policy.md`
(MIT is classified LOW; no rejected or unknown licenses).
