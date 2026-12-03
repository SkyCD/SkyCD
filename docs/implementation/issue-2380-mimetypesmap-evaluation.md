# Issue #2380: MimeTypesMap evaluation for built-in MIME lookups

## Verdict

Do not adopt `MimeTypesMap`. The package is license-compatible and runs on
.NET 10, but it would not replace
[`FileMimeTypeResolver`](../../src/SkyCD.Presentation/MediaCache/FileMimeTypeResolver.cs)
without adding a second override table that is larger than the code it removes.
It also cannot express the resolver's core contract: an unknown extension must
resolve to `null`, while `MimeTypesMap` returns `application/octet-stream` for
every input it does not recognise.

The curated table stays. No package is added, and the lookup values used by AI
scan exclusions, preview/metadata plugins and the MIME registry are unchanged.

## Candidate

Package facts were checked on 2026-12-04 against the NuGet registration and the
downloaded `1.0.9` package.

| Field | Value |
|---|---|
| Package | `MimeTypesMap` 1.0.9 |
| Published | 2024-12-14 (previous release 2019-06-27) |
| License | MIT — compliant with [dependency-policy.md](../legal/dependency-policy.md) |
| Target | `netstandard2.0`; compatible with .NET 10 |
| Dependencies | none (direct or transitive) |
| Source | <https://github.com/hey-red/MimeTypesMap>, generated from Apache `mime.types` |

License and .NET 10 compatibility are therefore not blockers. The decision rests
on functional fit.

## Method

A throwaway console harness referenced the packaged
`lib/netstandard2.0/MimeTypesMap.dll` and compared `MimeTypesMap.GetMimeType`
against the 98 entries in `FileMimeTypeResolver`. It also probed unknown
extensions, forward aliases and `MimeTypesMap.GetExtension`. The probe was not
committed.

## Lookup comparison

Of the 98 extensions in the current table:

| Result | Count |
|---|---|
| Identical MIME type | 68 |
| Package returns `application/octet-stream` | 20 |
| Package returns a different MIME type | 10 |

Core formats (`png`, `jpg`/`jpeg`, `gif`, `mp3`, `mp4`, `txt`, `pdf`, the Office
and OpenDocument types, `ttf`/`otf`/`woff`/`woff2`) match. The divergences are
concentrated in executables, archives and newer media, which are exactly the
formats the resolver exists to classify.

### Coverage loss — package returns `application/octet-stream`

| Extension | Current | `MimeTypesMap` |
|---|---|---|
| `.ocx` `.sys` `.scr` `.cpl` | `application/x-msdownload` | `application/octet-stream` |
| `.so` | `application/x-sharedlib` | `application/octet-stream` |
| `.dylib` | `application/x-mach-binary` | `application/octet-stream` |
| `.rpm` | `application/x-rpm` | `application/octet-stream` |
| `.gz` `.tgz` | `application/gzip` | `application/octet-stream` |
| `.tbz2` | `application/x-bzip2` | `application/octet-stream` |
| `.txz` | `application/x-xz` | `application/octet-stream` |
| `.lzma` | `application/x-lzma` | `application/octet-stream` |
| `.zst` `.tzst` | `application/zstd` | `application/octet-stream` |
| `.war` `.ear` | `application/java-archive` | `application/octet-stream` |
| `.heic` | `image/heic` | `application/octet-stream` |
| `.md` | `text/markdown` | `application/octet-stream` |
| `.azw3` `.fb2` | e-book types | `application/octet-stream` |

The packaged table also has no `gz`, `tgz` or `zst` keys at all, so the gaps are
real lookups, not harness artefacts.

### Different MIME type

| Extension | Current | `MimeTypesMap` |
|---|---|---|
| `.deb` | `application/vnd.debian.binary-package` | `application/x-debian-package` |
| `.rar` | `application/vnd.rar` | `application/x-rar-compressed` |
| `.ico` | `image/vnd.microsoft.icon` | `image/x-icon` |
| `.wav` | `audio/wav` | `audio/x-wav` |
| `.flac` | `audio/flac` | `audio/x-flac` |
| `.aac` | `audio/aac` | `audio/x-aac` |
| `.opus` | `audio/opus` | `audio/ogg` |
| `.aif` `.aiff` | `audio/aiff` | `audio/x-aiff` |
| `.m4v` | `video/mp4` | `video/x-m4v` |

Several of these old Apache values disagree with types the repository already
uses elsewhere. `GenDescCategory.MimeFromExtension` emits `audio/wav`,
`audio/flac`, `audio/aac` and `video/mp4` (for `.m4v`), and
`VideoScanEvidence.Detect` returns `audio/wav` and `audio/flac`. The current
table matches those callers; `MimeTypesMap` would not.

### Unknown extensions and aliases

- `MimeTypesMap.GetMimeType("file.qz32")` returns `application/octet-stream`,
  not `null`. `FileMimeTypeResolver.FromExtension` must return `null` so unknown
  types are never excluded by MIME type, and so callers such as
  `VideoScanEvidence` can tell "known extension" from "unknown".
- `MimeTypesMap.GetExtension("application/gzip")`, `("audio/wav")`,
  `("application/vnd.rar")`, `("application/zstd")` and `("text/markdown")` all
  return `bin`, the package's default extension. Unknown and known MIME types are
  indistinguishable in the reverse direction.
- Reverse lookup is single-valued (`image/jpeg` → `jpeg`), so the `jpg`/`jpeg`,
  `tif`/`tiff` and `htm`/`html` aliases cannot be reconstructed from the package
  API. Only the forward direction preserves them.
- `MimeTypesMap.AddOrUpdate` mutates a process-wide static dictionary. The host
  keeps overrides and plugin registrations isolated in `MimeTypeRegistry`; a
  mutable global table is a regression in that model.

## Behaviour that must be preserved

- **Stored content types.** `FileMimeTypeResolver.Resolve` returns the entry's
  `ContentType` property before any extension lookup. This is independent of the
  table and would stay intact.
- **User overrides and plugin registrations.** These live in `MimeTypeRegistry`,
  not in the resolver. However, `MimeTypeRegistry.ReadDefaults` merges
  `FileMimeTypeResolver.RegisteredExtensions` into its base set, so changing the
  resolver values would also change the registry defaults shown in the GenDesc
  picker and used for required-field rules.
- **AI scan exclusions.** `WellKnownAiScanExclusions` matches the MIME values the
  current table produces. Under `MimeTypesMap`, **17 extensions** that are
  excluded today would no longer match any default exclusion and would become
  eligible for AI scanning: `ocx`, `sys`, `scr`, `cpl`, `so`, `dylib`, `deb`,
  `rpm`, `gz`, `tgz`, `tbz2`, `txz`, `lzma`, `zst`, `tzst`, `war` and `ear`.
  That is a silent behaviour and safety regression, not a cosmetic value change.

## Why the custom table stays

- The resolver needs a three-state contract (known type, unknown, stored
  override). `MimeTypesMap` has a two-state contract with an
  `application/octet-stream` catch-all.
- Preserving current behaviour would require an override entry for the 30
  divergent extensions plus an `octet-stream`-to-`null` shim. The shim and
  override table would be longer and harder to audit than the 98-line table it
  replaces, so maintenance would increase rather than decrease.
- The repository already maintains a richer data source:
  `MimeTypeRegistry` is built from a pinned `mime-db` 1.54.0 snapshot (MIT) plus
  Debian `media-types` 13.0.0 (public domain). Adding a second, older
  Apache-based table would introduce a competing source of truth.
- The curated table is deliberately conservative. It classifies the executable
  and archive formats the AI scan policy depends on and returns `null`
  everywhere else, which `MimeTypesMap` cannot do.

## Licensing and .NET 10

`MimeTypesMap` 1.0.9 is MIT with no direct or transitive dependencies, so both
it and its resolved dependency tree pass the Trivy license gate, and its
`netstandard2.0` target runs on .NET 10. Neither check is the reason for
rejection; the lookup behaviour is.

## Outcome

No dependency is added. `FileMimeTypeResolver` keeps its curated table, and the
AI scan exclusions, preview/metadata lookups and MIME registry behaviour are
unchanged. If the table's maintenance should be reduced later, the lower-risk
direction is to derive the curated extension set from the bundled `mime-db`
snapshot instead of introducing a second package-backed table.
