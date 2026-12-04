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
skycd --help
skycd --version
```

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

Plugins can implement `ICliPluginCapability` to:

- add new commands (`CliContributionType.Command`)
- extend host command pipelines (`CliContributionType.Extension`)

Current extension points:

- `open`
- `convert`

Collision rules:

- Built-in command names are reserved.
- Duplicate plugin command paths are rejected deterministically with a clear error message.
- Extension contributions must target an existing extension point.
