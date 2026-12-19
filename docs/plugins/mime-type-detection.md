# MIME type detection plugin

Implements #2536 on the media capability contracts from #435
(`docs/plugins/media-capabilities.md`).

Repository: [SkyCD/SkyCD.Plugin.Metadata.MimeTypeDetect](https://github.com/SkyCD/SkyCD.Plugin.Metadata.MimeTypeDetect)
→ package `SkyCD.Plugin.Metadata.MimeTypeDetect`, plugin id `skycd.metadata-mime-type` (unchanged).
Source: `src/SkyCD.Plugin.Metadata.MimeTypeDetect/`; tests: `tests/SkyCD.Plugin.Metadata.MimeTypeDetect.Tests/`
in the plugin repository. Install it from **Options → Plugins → Browse** as **MIME Type Detection**.

## What it provides

One capability, discovered from assembly metadata without `plugin.json`:

| Capability | Type | Schema |
|---|---|---|
| Signature detection | `MimeTypeMetadataPlugin : IMediaMetadataCapability` | `skycd.file.mime-type` v1 |

The plugin claims every source (`*` extension, `*` content type) and publishes one text field:

| Key | Type | Meaning |
|---|---|---|
| `MimeType` | Text | Specific type detected from the file's leading bytes; **omitted** when detection is inconclusive |

A metadata provider that writes a text field named `MimeType` is a **content-type detector** for
the host. Detectors are ordinary gatherers in the shared `MetadataWorkQueue`: the built-in
`ConfigFileMimeTypeGatherer` and `ExtensionMimeTypeGatherer` run first at the highest priorities,
then plugin gatherers run in descending priority order. A detector matches a generic type in
`IsSupported` and writes the refined type into the shared property snapshot, so every later
gatherer receives the refined `MimeType`. A collector that only matches the detected MIME type is
already scheduled and runs after the detector because its `IsSupported` sees the updated type. A
source whose type is already specific is never second-guessed and the detector is skipped, which
also keeps the detector's identity out of the media cache for those files.

The refined type is stored in the catalog `MimeType` property only when the existing value was
generic or absent. `RequiredFieldRules` and `MediaMetadataService` read that stored type first and
fall back to the same bundled and configured extension resolution used by the built-in extension
stage. AI scan exclusions, descriptions and later scans therefore see the refined type even after
the original file is disconnected.

## Detection policy

The reader inspects at most 64 KiB from offset 0 through the bounded `IMediaSource`; no path is
received. Signature parsing is best effort: a detector that cannot read, times out or throws
produces no result, no failed record and no `PluginFailure`, and the remaining collectors still run.
Only a detector that succeeds with a value participates in refinement.

A type is reported only when it is specific and unambiguous:

- Matches must be complete and carry points; the highest-ranked matches must all agree on one MIME
  type after normalization.
- Generic values are never published or accepted: `*/*`, the `application/octet-stream` family,
  download placeholders and archive aliases such as `application/x-compressed`. An archive signature
  identifies a container, not the format inside it — a DOCX is also a ZIP — so containers keep the
  catalogued type instead of being relabelled by their outer wrapper.
- The current type is only replaced when it is absent, malformed or generic. A specific type such as
  `application/pdf`, from the file's own `ContentType` property or the curated extension map, always
  wins; deliberate conflicts are resolved by re-cataloguing, not by silently overwriting.
- Truncated, empty, random and text files without a known signature yield no value.

## Signature pack and dependency evaluation (2026-12-05)

The plugin uses **Mime-Detective 25.8.1**, an actively maintained signature library with
`netstandard2.0`, `net8.0` and `net9.0` assets that run on .NET 10. Its only declared dependency on
those targets is `System.Text.Json` 9.0.0 (MIT, .NET Foundation), which the .NET 10 shared framework
satisfies, so restore adds no extra runtime assembly. The package license is an MIT-based
license with an additional clause that forbids distributing a *derivative package* through a package
manager; SkyCD consumes and redistributes the unmodified library, which the grant explicitly allows,
and publishes no derivative Mime-Detective package. The Trivy classification gate in
[dependency-policy.md](../legal/dependency-policy.md) is unchanged: the license is permissive and any
unknown classification is reported without failing the gate.

Only the built-in **default** signature pack is used. The `Mime-Detective.Definitions.Condensed` and
`.Exhaustive` packs are derived from TrID data and require a paid TrID license for commercial use, so
they are deliberately not referenced. The default pack covers the common image, audio, video, PDF,
RTF, Office/OOXML, OpenDocument, XML and text signatures this feature needs; container formats
(ZIP, 7z, RAR, bzip2) match only as archives and are therefore left generic by design.

Alternatives considered:

- **Detecting by extension** is what the catalog already does; it cannot refine an extensionless or
  mislabelled file.
- **A hand-written signature table** would cover a few magic numbers but duplicates a maintained
  library, and the issue asked for a maintained .NET-compatible package evaluation first.
- **`HeyRed.Mime`** wraps native libmagic and adds a platform-native dependency for the same result.
- **`MimeTypesMap`** was already rejected for extension lookup (#2380) and is not a content sniffer.

The built inspector is shared and lazily created on first use (about 40 ms and 67 definitions); each
inspection of a 64 KiB header takes well under a millisecond.

## Relationship to format probes

`IMediaFormatProbe` answers "is this really my format?" for a plugin's own content. MIME detection is
the opposite direction: it identifies the file's format for every other provider. They compose — a
detector refines the type first, then the collectors (including probe-backed ones) are resolved and
run against the refined item.
