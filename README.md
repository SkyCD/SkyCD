[![Download SkyCD](https://img.shields.io/sourceforge/dt/skycd.svg)](https://sourceforge.net/projects/skycd/files/latest/download) [![License](https://img.shields.io/github/license/SkyCD/SkyCD.svg)](LICENSE)
# SkyCD
SkyCD is a program for indexing your files in CDs and CDs also. All indexing information is saved in text files, so anyone can edit or view with existing text editor/viewer. You can also send these files to your friends & they will know what CD you have.

License: BSD-2-Clause.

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

## Desktop launch from publish output

Run `bash tools/scripts/publish.sh` or `pwsh -File tools/scripts/publish.ps1` from the repository root.

- On Linux, move the published `linux-x64` folder to its final location, then run `bash install-linux-launcher.sh` from that folder once. Open **SkyCD** from the application menu. Run the installer again if you move the folder.
- On macOS, open `osx-x64/SkyCD.app` in Finder.

To see startup logs or invoke CLI commands, run the executable from your terminal. Use `./SkyCD.App` in the Linux publish folder or `./SkyCD.app/Contents/MacOS/SkyCD.App` in the macOS publish folder.

## Local persistence
SkyCD desktop now stores local data in Couchbase Lite under `%APPDATA%/SkyCD`:
- `catalog` collection: browser/catalog seed data.
- `settings` collection: application options (window state, plugin path, language, UI preferences).

Legacy VB.NET/WinForms code is archived for reference/migration and is non-default for new feature work.

![](https://a.fsdn.com/con/app/proj/skycd/screenshots/94408.jpg)

[![Download SkyCD](https://a.fsdn.com/con/app/sf-download-button)](https://sourceforge.net/projects/skycd/files/latest/download)
