# SkyCD CLI Usage

Supply a command to use the CLI or launch without arguments to start the desktop app.
On Windows, the same `SkyCD.App.exe` handles both. To make the shell wait for a
command to finish, run one of these examples from the app directory.

```powershell
.\SkyCD.App.exe --help | Out-Default
```

```batch
start "" /b /wait "SkyCD.App.exe" /?
```

The help aliases `/?` and `/h` are equivalent to `--help`. If you are running
a framework-dependent build and have .NET on your PATH, you can also run
`dotnet SkyCD.App.dll /?` from either shell.

## Commands

```text
skycd open <file> [--format <id>] [--json]
skycd convert --in <file> --out <file> [--in-format <id>] [--format <id>] [--overwrite] [--json]
skycd fileformats list [--json]
skycd plugins list [--json]
skycd plugins search [query] [--json]
skycd plugins install <package-id> [--json]
skycd plugins uninstall <plugin-or-package-id> [--json]
skycd plugins update [--json]
skycd plugins upgrade [plugin-or-package-id] [--json]
skycd plugins enable <plugin-id> [--json]
skycd plugins disable <plugin-id> [--json]
skycd --help
skycd --version
```

`plugins search` shows packages from the Marketplace and the repositories
saved in SkyCD's Options. An optional query matches the package ID or title.
Use the package ID shown there with `plugins install`. Use `plugins list` to
find installed plugin IDs and their status.

Run `plugins update` to refresh the local Marketplace index. Search, install and
upgrade use that index and fetch it automatically on first use. Run
`plugins upgrade` to upgrade all Marketplace installations to newer compatible
releases from their original feeds, or supply an ID to upgrade one plugin.
Uninstall applies to Marketplace installations. Enable and disable also work
with bundled plugins. Relaunch SkyCD when a command reports that a change is
pending.

## Logging

Add `--log-level 5` when launching the desktop app for detailed logging,
or add the option to a command such as `skycd --log-level Warning plugins list --json`.
Higher numbers show more messages. The levels are `0` (None), `1` (Critical),
`2` (Error), `3` (Warning), `4` (Information, the default), `5` (Debug), and
`6` (Trace).
You can also use the level names, which are case-insensitive. The option controls
the app's platform logger and leaves CLI output on its normal streams.

## Output Conventions

- Human-readable output is written to stdout by default.
- Machine-readable output can be requested with `--json`.
- Errors are written to stderr and return non-zero exit codes.

## Exit Codes

- `0`: success
- `2`: invalid arguments
- `3`: command execution failure
- `4`: plugin/CLI configuration error (e.g., command collision)
- `130`: cancelled (Ctrl+C)

## Plugin CLI Contributions

Plugins implement the marker contract `IConsolePluginCapability` to add new commands.
A command class declares its path with `[Command]`/`[Subcommand]` attributes and
joins the same case-insensitive registry as the built-in commands. Commands that
can emit machine-readable output implement `IConsoleCommandJsonOutput`; the host sets
`JsonOutput` before dispatch when the global `--json` flag is present.

Collision rules:

- Built-in command paths are registered first, so they are effectively reserved.
- Duplicate plugin command paths are rejected deterministically with a clear error message.
