# Shared standalone plugin release workflow

`.github/workflows/plugin-release.yml` validates and publishes standard `dotnet pack`
packages. Every plugin package goes through the reusable `plugin-package-host.yml`
gate. MotionDetector calls the same gate after its native aggregation and for manual mirrors.

## Validation and publication

The dependency chain is:

1. Restore locked dependencies, verify formatting, explicitly build the plugin, and run
   tests owned by the plugin repository on Linux and Windows. macOS is paused (SkyCD/SkyCD#2738).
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
`job.workflow_repository` and `job.workflow_sha`, so the shared scripts always come from the same
host revision as the workflow body. These context properties require GitHub.com and are unavailable
on GitHub Enterprise Server.

## Reference the host by branch

Call this workflow as `SkyCD/SkyCD/.github/workflows/plugin-release.yml@main` and leave every host
reference on a branch. A commit-SHA reference freezes the reusable workflow body at that revision,
so host CI changes reach the caller only after the caller bumps the pin: the macOS runner pause in
SkyCD/SkyCD#2738 stayed inert in 17 repositories until their pins moved. Reproducibility does not
come from the reference, it comes from the tag commit being on `origin/main`, `v<PackageVersion>`
matching the tag, and the committed `packages.lock.json` files.

`tools/scripts/ci/check-workflow-pins.ps1` rejects the three SHA forms (`uses: …@<sha>`,
`repository: SkyCD/<repo>` with `ref: <sha>`, and `skycd-ref: <sha>`) in the caller's own
workflows. The shared release job runs it for `pull_request` and `merge_group` only, because a
historical tag keeps the reference style it was cut with and must stay mirrorable.

Three build inputs then follow host `main`, and all three fail loudly rather than silently:

- `SkyCdSdkVersion` must equal the host's own pin, because the plugin resolves `SkyCD.UI` and the
  other host projects from that checkout. An older value fails restore with `NU1605`
  (detected package downgrade).
- `packages.lock.json` records the host `Project` graph, so it has to be regenerated against the
  same checkout: `dotnet restore <project> --force-evaluate -p:SkyCDHostRoot=<host main>`. The
  shared release job restores with `--locked-mode`, so a stale lock fails with `NU1004` on the
  plugin's own pull request.
- `NuGet.Config` maps package ids to feeds, and the host checkout adds ids the plugin never used
  while it was pinned. Every id host `main` resolves has to appear in the caller's
  `<packageSourceMapping>`; a missing one fails with `NU1101` and
  `PackageSourceMapping is enabled, the following source(s) were not considered`. Mirror the host's
  `<packageSources>` and `<packageSourceMapping>` blocks, and keep an id on one source so the locked
  content hash stays reproducible.

A branch reference therefore trades the one-time pin bump for a lock, SDK and source-mapping refresh
whenever the host changes a dependency. That refresh is visible in the repository that needs it,
instead of the host CI change being quietly ignored, as happened with the paused macOS runners.

## Caller example

Preserve the caller name `Plugin NuGet` when an existing Pages workflow listens for that
workflow's completion. Reference the reviewed SkyCD branch, never a commit SHA (see
"Reference the host by branch").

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
    uses: SkyCD/SkyCD/.github/workflows/plugin-release.yml@main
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
- `skycd-ref` pins the build host for projects that reference host source during
  compilation. Use `main`, which keeps the build host aligned with the branch reference; a
  commit SHA is rejected by the reference gate (SkyCD/SkyCD#2743). Locks that record host
  `Project` entries are computed from that checkout, so regenerate them against `main` when
  moving off a SHA. The mandatory package installation gate always uses the pinned
  reusable workflow revision, so it checks whether the package installs on the
  supported host independently of the plugin's build dependencies.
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

1. Move tests that assert a plugin's behavior to its standalone repository. The shared
   release workflow discovers test projects under `tests/` and runs them against
   the source checked out for the release.
2. Keep host API tests in SkyCD. Use test fixture capabilities to verify discovery,
   registration, invocation, settings and UI hosting against the published contracts.
3. Publish through the shared workflow. It runs the production installer on the
   selected package from an in-memory feed, which also works for the first release.
   Switch the host to the published package after the initial release when the plugin
   was previously bundled.

MotionDetector and other pipelines that build their own artifact can call
`plugin-package-host.yml` directly with the artifact or a published release tag.
Keep publication dependent on successful package installation. For a manually
mirrored asset, compare the download against the digest returned by that job.

Old tags used for manual mirroring must contain any configured hook scripts. A missing hook
fails validation rather than silently dropping the check. Adding this foundation does not
make historical tags or bespoke native aggregation pipelines immediately migration-ready.

## Manual batch releases

Run **Release unreleased standalone plugins** (`release-standalone-plugins.yml`) from
SkyCD's Actions page on `main`. This is a separate dispatcher, not a replacement for
plugin release pipelines. Its default `dry-run: true` previews without creating branches,
PRs or tags. Disable dry run to release, with at most two repositories processed at once.

SkyCD Bot authenticates live jobs with a short-lived installation token scoped to one plugin
repository. Configure `SKYCD_BOT_CLIENT_ID` as a repository variable and `SKYCD_BOT_PRIVATE_KEY`
as a repository secret. The app requires contents and pull requests write access, plus Actions,
checks and commit statuses read access. Existing merge and tag rules apply. Plugin publication
uses each plugin pipeline's own token.

Enter a repository name such as `SkyCD.Plugin.FileFormat.NativeSkyCD` to run a single plugin.
With dry run enabled, a single-plugin run verifies SkyCD Bot authentication with a read-only
installation token. A full dry run uses the workflow's normal `GITHUB_TOKEN`.

Discovery includes public, active, non-fork `SkyCD.Plugin.*` repositories. A stable GitHub
release containing the repository's named `.nupkg` is the published baseline. Only changes
outside `.github/` and `tests/` trigger a bump. Versions must be literal stable
`major.minor.patch` properties in project files or `Directory.Build.props`; unsupported or
ambiguous layouts fail rather than guessing. Companion project versions are bumped in the
same PR. The next version is one minor above the highest declared, tagged or published
version, with patch reset to zero. Projects whose primary version is a prerelease are skipped.

The dispatcher waits for checks and normal review/merge requirements before tagging the
merged bump. It does not force merge, replace tags or repin the host's package references.
A timeout leaves the PR/tag intact: resolve review/check failures or rerun the plugin's
failed tag workflow, then retry the batch. Existing unfinished release tags are not bumped
again. Per-repository results appear in the Actions job summaries. Publication confirmation
checks the primary GitHub release asset; marketplace Pages propagation is separate.

## Local checks and rollout

```sh
dotnet test tests/SkyCD.Plugin.Release.Tests --configuration Release
```

The regression suite uses fake registry/release adapters and local Git/ZIP fixtures. It does
not publish. Pilot a simple plugin with `publish: false`, verify all three OS results and the
selected artifact, then preserve its existing native/host checks before enabling publication.
GitHub runner execution, authentication redirects and all platform-native hooks still require
that pilot; local unit tests cannot establish the complete hosted workflow behavior.
