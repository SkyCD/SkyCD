[![Download SkyCD](https://img.shields.io/sourceforge/dt/skycd.svg)](https://sourceforge.net/projects/skycd/files/latest/download) [![License](https://img.shields.io/github/license/SkyCD/SkyCD.svg)](LICENSE)
# SkyCD
SkyCD is a program for indexing your files in CDs and CDs also. All indexing information is saved in text files, so anyone can edit or view with existing text editor/viewer. You can also send these files to your friends & they will know what CD you have.

## Catalogs and exports

Use `*.ascd` to save SkyCD catalogs. JSON, TOML, XML, YAML, and CSV are available through **File → Export**. Dedicated third-party catalog plugins continue to open their own schemas.

Conversion opens the source in a temporary catalog repository, then exports from that repository using the destination writer. For existing SkyCD JSON, TOML, XML, YAML, or CSV catalogs, open them with the SkyCD version that wrote them and save an ASCD copy. Review any data-loss warnings in that version.

## Development
New development is done in the main stack only.

Primary entrypoints:
- solution: `SkyCD.slnx`
- CI workflow: `.github/workflows/ci.yml`
- [documentation by purpose](docs/README.md)

Useful local commands:
```powershell
dotnet restore SkyCD.slnx
dotnet build SkyCD.slnx --configuration Release
dotnet test SkyCD.slnx --configuration Release
dotnet format SkyCD.slnx --verify-no-changes
```

The default host suite uses repository fixtures for host behavior. Format-specific
regressions belong in the plugin repositories. To additionally exercise standalone
Marketplace plugins, stage compatible built plugin files in separate directories named
after their assemblies, such as `/path/to/plugins/SkyCD.Plugin.FileFormat.LegacySkyCD/`.
Include each plugin's runtime dependencies beside its entry assembly. The four test
projects that import `tests/MarketplaceConformance.targets` list the required assemblies.

```powershell
dotnet test SkyCD.slnx --configuration Release -p:SkyCDMarketplaceTestPlugins=/path/to/plugins
```

The optional suite references those files directly and uses the formatter version required by the staged writers.
Its restore locks are generated under each project's `obj/` directory, keeping the normal host lock files unchanged.

Build output is regenerable, so it is always safe to reclaim. Each host copies only its own
platform's native assets and no native debug symbols, which keeps a Release build of `tests/` around
15 GB; if the disk still gets tight, `dotnet clean SkyCD.slnx --configuration Release` (or deleting
`tests/**/bin`) removes it.

## Local persistence
SkyCD stores local data in Couchbase Lite under the platform application data directory (`%APPDATA%/SkyCD` on Windows). Set `SKYCD_DATABASE_DIRECTORY` to use a different directory.
- `catalog` collection: browser/catalog seed data.
- `settings` collection: application options (window state, plugin path, language, UI preferences).

The desktop saves the default catalog password in the operating system's credential store.
On Linux, this requires `libsecret-tools` and an unlocked Secret Service such as GNOME Keyring.

The [archived VB.NET/WinForms sources](https://github.com/SkyCD/SkyCD/tree/46e7c9fd11208d5f2405ae62088d601c3659c915/legacy) are available in Git history.

![](https://a.fsdn.com/con/app/proj/skycd/screenshots/94408.jpg)

[![Download SkyCD](https://a.fsdn.com/con/app/sf-download-button)](https://sourceforge.net/projects/skycd/files/latest/download)