# Legacy Plugin Compatibility Matrix (v2 -> v3)

| Legacy Plugin | Legacy Extension(s) | v3 Status | Notes |
|---|---|---|---|
| TextFormat | `.scd` | Implemented | v3 plugin `SkyCD.Plugin.FileFormat.LegacySkyCD` with read/write + fixture round-trip tests (#71) |
| CompressedTextFormat | `.cscd` | Implemented | Same v3 plugin; compressed round-trip tests (#72) |
| SkyCDNativeFormat | `.ascd` | Implemented | `SkyCD.Plugin.FileFormat.NativeSkyCD`; reads 1.0 and 2.0, writes 2.0 (#2701) |

`SkyCD.Plugin.FileFormat.LegacySkyCD` keeps the `SkyCD.Plugin.Legacy.Scd` id and exposes both SCD formats. `SkyCD.Plugin.FileFormat.CompressedTextSkyCD` exposes CSCD through its own toggle. NativeSkyCD exposes ASCD through its own toggle.

## Binary Compatibility
- v2 `.NET Framework` plugin binaries are **not** loaded in v3 runtime.
- Migration path: port plugin to the `SkyCD.SDK` package and provide `plugin.json` manifest.

## Known Compatibility Limits
- `.scd` output normalizes size formatting (`KB/MB/GB`) and skips comment/empty lines.
- `.ascd` importer accepts original 1.0 SQL-style rows and 2.0 JSON rows.
- `.ascd` payload is parsed as data only; no SQL execution, additional SQL statements, or script batches are supported.
