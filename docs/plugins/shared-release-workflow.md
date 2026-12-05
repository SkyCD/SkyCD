# Shared standalone plugin release workflow

`.github/workflows/plugin-release.yml` validates and publishes standard `dotnet pack`
packages. Every plugin package goes through the reusable `plugin-package-host.yml`
gate. MotionDetector calls the same gate after its native aggregation and for manual mirrors.

## Validation and publication

The dependency chain is:

1. Restore locked dependencies, verify formatting, explicitly build the plugin, and run
   standalone tests on Linux, Windows and macOS. When `host-integration: true`, also
   build the very same plugin revision against the selected host and run its required
   host integration tests before packing.
2. Pack on Linux. For release requests, require the exact tag commit to be on `origin/main`
   and require `v<PackageVersion>` to match the tag. Reuse an existing release asset when present.
3. Install the exact selected package using the SkyCD host installer at the reusable
   workflow revision. The test uses an in-memory feed, so an initial package can be checked
   before it exists on GitHub Packages. Companion contracts are libraries and follow
   the package integrity checks without a plugin installation.
4. Check the selected package's identity, integrity and marketplace size limits on all three
   operating systems, then run the repository's optional native/package validator.
5. Publish only after every preceding job succeeds and publication is explicitly enabled.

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
      host-integration: true
      # For a validation-only pilot, omit publish or set it to false.
```

No additional secret or PAT is required; the workflow uses the caller's `GITHUB_TOKEN`.
The caller repository must have the package read/write access it already needs to restore
dependencies and publish to the SkyCD GitHub Packages feed.

## Explicit compatibility and validation inputs

- `package-id` and `project` override repository-name/project-location discovery.
- `host-integration: true` gates packing and publication on the host test job. Set it
  in the initial extraction PR. Existing callers without this input retain their existing
  release checks until they adopt the gate.
- `skycd-ref` overrides the host revision used across integration, build, pack and
  verification. With the gate enabled, it defaults to the resolved reusable workflow commit.
  Pin the workflow to a reviewed commit for reproducible runs. The standalone
  `plugin-host-tests.yml` workflow uses the same default when called directly.
  Release gating always uses the runner from the reusable workflow commit, so its
  host override must contain the test traits and substitution targets. Existing
  direct callers can continue using the runner from their pinned host revision.
- `test-script` names a repository-relative `.ps1` invoked from the plugin root on all
  three operating systems with `-Configuration Release` after the standard tests.
- `native-package-check` opts a plugin with native libraries into the separately maintained
  package validation action. It runs on each operating system against the selected artifact,
  including when an older published version is mirrored. Plugins without native libraries
  leave this input empty.
- `package-check-script` names a repository-relative `.ps1` invoked on all three operating
  systems with `-PackagePath <absolute-selected-nupkg>` after the final artifact is selected.

For example, use the action's Pdf/Image dependency or Video decoder validation mode for
those plugins. A `package-check-script` may return early on operating systems
where an installed-payload smoke test does not apply. Installed-payload tests should extract
the supplied package, remove development runtime fallbacks, and exercise the real decoder
or encoder; checking files in the build output is insufficient. Hooks can build their test
harness as needed, and must fail with a nonzero exit code when validation fails.

Keep intentional Debug configurations and plugin-specific main-push tests until
equivalent coverage exists. Feed generation remains separate. Preserve per-plugin host
version bounds and platform metadata.

## Bootstrap an extraction

1. While the plugin still builds in the host, mark the required host test classes or
   methods with a literal `[Trait("HostPlugin", "SkyCD.Plugin.Kind.Subject")]` in their
   existing test projects. The trait value is the plugin project filename without
   `.csproj`. Use multiple traits on tests shared by several plugins. Keep the tests
   under `tests/<project-name>/` and the project at `tests/<project-name>/<project-name>.csproj`.
2. Land those tests in SkyCD while the plugin still has a normal project reference. In
   the standalone repository's initial workflow, reference that host commit and set
   `host-integration: true`. The runner substitutes the standalone project for the
   bundled reference throughout the host graph. A sibling `<PluginId>.Contracts`
   project follows the same rule for its package or bundled project reference.
3. Publish the initial package through the gated workflow. The subsequent host cutover
   can switch its project references to package references. The runner also substitutes
   those, so the standalone workflow can advance its host revision with its normal
   compatibility updates.

Each discovered test project must resolve the standalone source and report at least one
passing test under the trait filter. Platform-specific tests can skip. Missing coverage,
broken source substitution, build errors and test failures stop the release. A manual mirror runs host tests against the requested plugin
tag. If the combination is incompatible, supply a compatible reviewed host SHA containing
the substitution targets and required tests.

To run the same gate from a SkyCD checkout:

```powershell
pwsh -File tools/scripts/ci/test-standalone-plugin.ps1 -PluginProject ../plugin/src/SkyCD.Plugin.Kind.Subject/SkyCD.Plugin.Kind.Subject.csproj
```

Old tags used for manual mirroring must contain any configured hook scripts. A missing hook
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
