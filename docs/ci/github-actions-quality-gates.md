# GitHub Actions Quality Gates (v3)

This document describes the default CI checks for pull requests and pushes.
Default CI validates only the v3 solution path (`SkyCD.slnx`) and does not build legacy solutions.

## Workflows
- `ci`:
- `style` job runs `dotnet format --verify-no-changes`, `tools/scripts/ci/check-naming.ps1`,
  `tools/scripts/ci/check-plugin-icons.ps1` and `tools/scripts/ci/check-workflow-pins.ps1` (host
  references by branch, not commit SHA; SkyCD/SkyCD#2743).
- `build-test` job restores, builds, and tests `SkyCD.slnx` on `ubuntu-latest` and `windows-latest`, with
  at most two OS jobs running at a time (`max-parallel: 2`). `macos-latest` is paused (SkyCD/SkyCD#2738).
- `license-compliance` job scans dependency licenses with Trivy and fails on CRITICAL/HIGH licenses.
- `sbom` job (weekly `schedule` and `workflow_dispatch` only) generates the CycloneDX SBOM release artifact.
- `dependabot-automerge`:
- Dependabot-only metadata, approval, and auto-merge workflow.

## Required Branch Protection Checks
For `main`, branch protection currently requires only:
- `License Compliance`

The `Build & Test (...)` checks report the remaining gates but are not individually required.

## Change Detection
The `ci` workflow filters runs at the trigger with `paths-ignore`, so documentation-only pushes and
pull requests never start a run.

- Ignored paths: `docs/**`, the root `AGENTS.md`, `README.md`, `CONTRIBUTING.md`,
  `CODE_OF_CONDUCT.md`, `SECURITY.md`, `CHANGELOG.md`, `.gitignore`, `.gitattributes`, `.mailmap`,
  `.github/ISSUE_TEMPLATE/**`, `.github/PULL_REQUEST_TEMPLATE*`, `.github/agents/**`,
  `.github/dependabot.yml` and `.run/**`.
- Any other changed path runs the full gate. This includes `LICENSE`, `NOTICE`, plain `.txt` files
  and markdown outside `docs/`, so license-related edits are always validated; `src/`, `tests/`,
  `Plugins/`, `tools/`, project and solution files, workflow changes, `.editorconfig`,
  `NuGet.Config`, `trivy.yaml`, lock files and assets such as images, `.axaml` and `.resx` files also
  run.
- `schedule` and `workflow_dispatch` runs are not path-filtered.

Note: GitHub leaves the checks of a path-filtered workflow pending, so a pull request that only
touches ignored paths reports no `ci` checks. While `License Compliance` is a required check on
`main`, those pull requests cannot merge until another workflow reports that check or the check is
removed from the required list.

## Test Results and Artifacts
- CI publishes per-OS TRX results under `artifacts/test-results/<os>/`.
- The per-OS artifacts are named `test-results-<os>`.
- License compliance reports are published as `license-artifacts`.

## Timeouts and Hang Diagnostics
Every job declares `timeout-minutes` (style 10, build-test 30, license 10, sbom 20), and the test step
is capped at 20 minutes, so a stuck test host can no longer hold a run open until GitHub's 6-hour limit.
- A failing test, crashed test host, or failed build fails the job immediately; there is no automatic retry.
- Test output streams straight to the job log: no `tee` and no redirect, so a test host that outlives
  `dotnet test` cannot hold a pipe open and stall the step after the last result.
- `dotnet test` runs with `--blame-hang --blame-hang-timeout 5m --blame-hang-dump-type none`, so a test
  that never completes fails its project after five minutes and writes a sequence file naming it.

## Runtime and Flaky-Risk Notes
- Matrix execution increases runtime during SDK/dependency update waves.
- Cross-platform differences (path handling, file locking, line endings) can cause intermittent failures.
- If a flaky test is suspected:
- inspect TRX artifacts from failed jobs.
- quarantine/annotate the test and link a tracking issue.
- require two consecutive green reruns before merge.
