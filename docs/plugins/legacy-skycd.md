# Legacy SkyCD Catalog Formats (`legacy-skycd`)

Install **Legacy SkyCD Formats** from the plugin marketplace to open and save both SCD catalog variants.
`SkyCD.Plugin.FileFormat.CompressedTextSkyCD` handles CSCD catalogs. Install **SkyCD Compressed Text Format** from the plugin marketplace.

| Format id | Extension | Display name | Read | Write |
| --- | --- | --- | --- | --- |
| `legacy-scd` | `.scd` | SkyCD Legacy Text Format | Yes | Yes |
| `legacy-scd-binary` | `.scd` | SkyCD Legacy Binary Format | No (the text reader imports both) | Yes |
| `legacy-cscd` | `.cscd` | SkyCD Compressed Text Format | Yes | Yes |

SkyCD discovers both plugins through assembly metadata and capability types. Each format has a
separate entry in Open or Save As where supported.

## Text format (`.scd`)

Line oriented UTF-8 text. Blank lines and lines whose first non-space character is `#` are ignored.
Every other line is one catalog entry:

```
<path>
<path-with-[size]>
```

A size token sits at the start of the final `\`-separated segment and wins over any bracketed text
in earlier segments or in the file name, so `[Disk]\Folder [2023]\[1.5        MB   ] File [Remix].txt`
is a file named `File [Remix].txt` in `[Disk]\Folder [2023]` with 1572864 bytes. A line without a
valid size token in its final segment is a directory.

Accepted size units are `Bits`, `Bytes`/`B`, `KB`, `MB`, `GB` and `TB`, case-insensitive, with `.`
or `,` as the decimal separator. Sizes are written back with the original ten-character numeric field
and unit padding (`[1.171875   KB   ]`). The Save As preview reports size precision loss when
that field cannot preserve the original byte count.

Reading `.scd` first checks for the `# SkyCD File` signature and delegates binary catalogs to the
VB6 binary reader, so both variants open through `legacy-scd`. Writing offers the text and binary
layouts as separate Save As choices.

## VB6 binary format (`.scd`, `legacy-scd-binary`)

The binary layout is the VB6 `skyFileProperties` structure followed by a flat node table: each node
stores its parent key, key and display text as Windows-1252, `UInt16`-length-prefixed strings. The
writer reproduces the historical layout byte for byte (fixed 127-byte header, 5392-byte properties
block, `OLE Automation` date and node count) and numbers nodes `n0000001` upwards in path order.
Characters outside Windows-1252 are written as `?`; the binary layout stores only the legacy tree,
so modern-only metadata is dropped.

The reader validates the node count, rejects truncated headers, empty or duplicate keys, missing or
cyclic parents and embedded nulls with typed failures that name the reason (`Invalid legacy binary
SCD catalog: ...`).

## Compressed text format (`.cscd`)

Deflate-compressed text using exactly the `.scd` line grammar and size parsing, plus the same
`[size] ` prefix in the final segment. Compression is applied around the text stream only; no header
is added. Reading and writing share the text format's parser and formatter, so a `.scd` and a
`.cscd` holding the same entries import identically.

## Advanced format (`.ascd`)

Install **Native SkyCD Format** from the marketplace to open and save ASCD catalogs. The plugin
source and format tests live in [SkyCD.Plugin.FileFormat.NativeSkyCD](https://github.com/SkyCD/SkyCD.Plugin.FileFormat.NativeSkyCD).
Original catalogs use deflate-compressed text with the `# format: skycd-nf 1.0` header
and SQL-style `INSERT INTO list (...) VALUES (...)` rows. The reader parses those rows as
data.
Legacy type names are normalized when read and retained through the `legacyType` field.

Every save writes `# format: skycd-nf 2.0`, optional catalog metadata and one JSON
document per entry. Version 2.0 stores entry properties as a JSON object with non-empty string keys.
Values can be strings, numbers, booleans, null, arrays or objects. The reader also decodes property
XML in version 1.0 catalogs. The desktop database supports signed and unsigned 64-bit integers
and finite doubles. SkyCD reports data loss when saving desktop property values that the app
cannot round-trip in their original form.

Entry status names are stored in the internal JSON field `skycd.status_name`. On open, SkyCD
resolves the name case-insensitively against the app’s status definitions. Unmatched names are
retained for subsequent ASCD saves and splits. The reader also accepts earlier status fields.

## Plugin identity and migration

LegacySkyCD keeps the `SkyCD.Plugin.Legacy.Scd` id for both SCD variants. CompressedTextSkyCD uses
the historical `SkyCD.Plugin.Legacy.Cscd` plugin id and keeps the `legacy-cscd` format id.
The Native SkyCD Format plugin handles ASCD separately.

## Tests

`tests/SkyCD.Plugin.FileFormat.LegacySkyCD.Tests` covers the owned text/binary `.scd` fixtures, the
historical `gamez.scd` sample, malformed binary trees, size parsing and padding, and registration of
the SCD, CSCD and ASCD capabilities. CSCD format tests live in the standalone plugin repository.
