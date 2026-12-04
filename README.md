[![Download SkyCD](https://img.shields.io/sourceforge/dt/skycd.svg)](https://sourceforge.net/projects/skycd/files/latest/download) [![License](https://img.shields.io/github/license/SkyCD/SkyCD.svg)](LICENSE)
# SkyCD
SkyCD is a program for indexing your files in CDs and CDs also. All indexing information is saved in text files, so anyone can edit or view with existing text editor/viewer. You can also send these files to your friends & they will know what CD you have.

License: BSD-2-Clause.

## Catalogs and exports

Use `*.skycd` for native SkyCD catalogs. JSON, TOML, XML, YAML, and CSV are available through **File → Export**. Dedicated third-party catalog plugins continue to support their own file formats, including vendor schemas that use these extensions.

To migrate a native SkyCD JSON catalog, keep the original and give a copy the `.skycd` extension. The native schema and file contents stay the same. For existing SkyCD TOML, XML, YAML, or CSV catalogs, open them in the earlier SkyCD version that wrote them, save a native JSON copy, then give that copy the `.skycd` extension. The copy can only preserve information present in the original file.

## Development
New development is done in the main stack only.

Primary entrypoints:
- solution: `SkyCD.slnx`
- CI workflow: `.github/workflows/ci.yml`
- architecture docs: `docs/architecture/`

Useful local commands:
```powershell
dotnet restore SkyCD.slnx
dotnet build SkyCD.slnx --configuration Release
dotnet test SkyCD.slnx --configuration Release
dotnet format SkyCD.slnx --verify-no-changes
```

Build output is regenerable, so it is always safe to reclaim. Each host copies only its own
platform's native assets and no native debug symbols, which keeps a Release build of `tests/` around
15 GB; if the disk still gets tight, `dotnet clean SkyCD.slnx --configuration Release` (or deleting
`tests/**/bin`) removes it.

## Local persistence
SkyCD desktop now stores local data in Couchbase Lite under `%APPDATA%/SkyCD`:
- `catalog` collection: browser/catalog seed data.
- `settings` collection: application options (window state, plugin path, language, UI preferences).

Legacy VB.NET/WinForms code is archived for reference/migration and is non-default for new feature work.

![](https://a.fsdn.com/con/app/proj/skycd/screenshots/94408.jpg)

[![Download SkyCD](https://a.fsdn.com/con/app/sf-download-button)](https://sourceforge.net/projects/skycd/files/latest/download)
