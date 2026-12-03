# Shared standalone plugin release workflow

Issue #2201 introduces `.github/workflows/plugin-release.yml` as an opt-in foundation.
Existing plugin repositories have not been migrated. The workflow currently supports one
standard `dotnet pack` package per repository; MotionDetector's native aggregation remains
in its custom pipeline.

## Validation and publication

The dependency chain is:

1. Restore locked dependencies, verify formatting, explicitly build the plugin, and run
   standalone tests on Linux, Windows and macOS.
2. Pack on Linux. For release requests, require the exact tag commit to be on `origin/main`
   and require `v<PackageVersion>` to match the tag. Reuse an existing release asset when present.
3. Check the selected package's identity, integrity and marketplace size limits on all three
   operating systems, then run the repository's optional native/package validator.
4. Publish only after every preceding job succeeds and publication is explicitly enabled.

`publish` defaults to `false`. Even with `publish: true`, publication is restricted to tag
pushes or a manual dispatch with an explicit `version`. PRs, merge groups, workflow-run
events and branch pushes cannot publish. Validation and plugin hooks receive read-only
permissions; the write-capable publication job runs only the pinned shared helpers.

Manual `version` requests check out that exact existing tag and require its published
release asset. They never substitute a rebuilt package when the asset is missing.
Existing release and registry packages must be byte-identical to the selected artifact.
Registry authentication errors fail the run; only a package download's HTTP 404 means
the version is absent. Uploads do not overwrite release assets or use `--skip-duplicate`.
Concurrent external publication conflicts therefore fail safely and can be retried.

The helper is a dependency-free .NET 10 console tool; PowerShell invokes it on every runner. Its own checkout follows
`job.workflow_repository` and `job.workflow_sha`, so pinning the reusable workflow also
pins its scripts. These context properties require GitHub.com and are unavailable on
GitHub Enterprise Server.

## Caller example

Preserve the caller name `Plugin NuGet` when an existing Pages workflow listens for that
workflow's completion. Pin `REVIEWED_SHA` to the reviewed SkyCD commit containing this workflow.

```yaml
name: Plugin NuGet
on:
  pull_request:
  merge_group:
  push:
    branches: [main]
    tags: ['v*']
  workflow_dispatch:
    inputs:
      version:
        description: Existing release version to mirror
        type: string
        required: false

permissions:
  contents: read
  packages: read

jobs:
  release:
    permissions:
      contents: write
      packages: write
    uses: SkyCD/SkyCD/.github/workflows/plugin-release.yml@REVIEWED_SHA
    with:
      publish: ${{ github.ref_type == 'tag' || (github.event_name == 'workflow_dispatch' && inputs.version != '') }}
      version: ${{ inputs.version || '' }}
      # For a validation-only pilot, omit publish or set it to false.
```

No additional secret or PAT is required; the workflow uses the caller's `GITHUB_TOKEN`.
The caller repository must have the package read/write access it already needs to restore
dependencies and publish to the SkyCD GitHub Packages feed.

## Explicit compatibility and validation inputs

- `package-id` and `project` override repository-name/project-location discovery.
- `skycd-ref` checks out the selected host revision into `.host/SkyCD` in each build or
  verification job. Use a reviewed immutable SHA for reproducible host-dependent plugins.
- `test-script` names a repository-relative `.ps1` invoked from the plugin root on all
  three operating systems with `-Configuration Release` after the standard tests.
- `native-package-check` selects a validator from the pinned shared .NET helper.
  `windows-x64-dependencies` preserves Image/Pdf checks: require one plugin `.deps.json`,
  read its active runtime target, require Windows x64 native DLL declarations, and require
  every declared DLL at the manifest-relative package path. `video-windows-x64` requires
  exactly one `OpenCvSharpExtern.dll` and `opencv_videoio_ffmpeg4130_64.dll`, each at
  `lib/net10.0/runtimes/win-x64/native/`. Unknown modes fail. These structural checks run
  on the selected immutable artifact on every OS, including historical release assets.
- `package-check-script` names a repository-relative `.ps1` invoked on all three operating
  systems with `-PackagePath <absolute-selected-nupkg>` after the final artifact is selected.

For Image/Pdf use `native-package-check: windows-x64-dependencies`; for Video use
`native-package-check: video-windows-x64`. Additional installed-payload checks can use a
`package-check-script`. A script may return early on operating systems
where an installed-payload smoke test does not apply. Installed-payload tests should extract
the supplied package, remove development runtime fallbacks, and exercise the real decoder
or encoder; checking files in the build output is insufficient. Hooks can build their test
harness as needed, and must fail with a nonzero exit code when validation fails.

Keep existing dedicated host-integration workflows during migration: `skycd-ref` supplies
build references but does not replace the host's integration suites. Keep intentional
Debug configurations and plugin-specific main-push tests until equivalent coverage exists.
Feed generation remains separate; preserve per-plugin host version bounds and platform metadata.

Trusted native modes do not require scripts in historical tags. Old tags used for manual
mirroring must still contain any configured repository-local hook scripts. A missing hook
fails validation rather than silently dropping the check. Adding this foundation does not
make historical tags or bespoke native aggregation pipelines immediately migration-ready.

## Local checks and rollout

```sh
dotnet test tests/SkyCD.Plugin.Release.Tests --configuration Release
```

The regression suite uses fake registry/release adapters and local Git/ZIP fixtures. It does
not publish. Pilot a simple plugin with `publish: false`, verify all three OS results and the
selected artifact, then preserve its existing native/host checks before enabling publication.
GitHub runner execution, authentication redirects and all platform-native hooks still require
that pilot; local unit tests cannot establish the complete hosted workflow behavior.

The shared Windows verification job also runs the trusted installed Image probe for
`SkyCD.Plugin.Metadata.Image`. It extracts the already selected and verified package with
the same bounded ZIP validation, loads the packaged entry DLL and its managed/native
dependencies in isolation, and checks equivalent SVG and SVGZ metadata and JPEG previews.
The probe comes from the pinned shared workflow revision, so mirroring historical tags
does not require test classes or scripts in those tags. Missing or incompatible
capabilities fail verification and block publication. The harness references only
`SkyCD.SDK` 3.0.0-alpha.7 (BSD-2-Clause, no transitive packages), restored with the read-only
GitHub Packages credentials; it carries no renderer or native decoder dependencies.
Extraction files are removed by the Windows job after the probe process exits.

The historical Image v0.1.0 asset has doubled RID/native path segments, so its
manifest-declared Skia native DLL is absent and the installed probe rejects it. CI pins
that asset by SHA-256 and requires this failure; a separate synthetic package correcting
only those duplicated paths is the positive Windows control. The original release asset
is neither modified nor published by this test. Dependency failures are included in empty
preview diagnostics because the plugin itself catches native load failures.

The probe permits SkiaSharp’s Kernel32 bootstrap calls only through the absolute Windows
system directory. Every other native name, including libSkiaSharp, still requires a
manifest-resolved path inside the extracted selected package; no general system/search-path
fallback is enabled.
