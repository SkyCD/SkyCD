# GitHub Actions Quality Gates (v3)

This document describes the default CI checks for pull requests and pushes.
Default CI validates only the v3 solution path (`SkyCD.slnx`) and does not build legacy solutions.

## Workflows
- `ci`:
- `changes` job classifies the paths touched by the run (see [Change Detection](#change-detection)).
- `style` job runs `dotnet format --verify-no-changes`.
- `build-test` job restores, builds, and tests `SkyCD.slnx` on `ubuntu-latest`, `windows-latest`, and
  `macos-latest`, with at most two OS jobs running at a time (`max-parallel: 2`).
- `license-compliance` job scans dependency licenses with Trivy and fails on CRITICAL/HIGH licenses.
- `sbom` job (weekly `schedule` and `workflow_dispatch` only) generates the CycloneDX SBOM release artifact.
- `dependabot-automerge`:
- Dependabot-only metadata, approval, and auto-merge workflow.

## Required Branch Protection Checks
For `main`, branch protection currently requires only:
- `License Compliance`

The `Build & Test (...)` checks report the remaining gates but are not individually required.

## Change Detection
The `changes` job decides whether the run touches code at all, so documentation and repository
meta changes do not spend runner minutes on the full gate.

- For pull requests it diffs `github.event.pull_request.base.sha` against the checked-out merge
  commit; for pushes to `main` it diffs `github.event.before` against `github.sha`.
- Documentation, plain text and repository meta paths skip the gate:
  - `docs/**`, plus `README`, `CHANGELOG`, `LICENSE`, `NOTICE`, `COPYING`, `CODE_OF_CONDUCT`,
    `CONTRIBUTING`, `SECURITY` and `AGENTS` files with a `.md` or `.txt` extension.
  - Extensionless `LICENSE`, `NOTICE` and `COPYING`, `.gitignore`, `.gitattributes` and `.mailmap`.
  - `*.txt` anywhere, for example the `THIRD-PARTY-NOTICES.txt` and `Licenses/*.txt` files copied to
    the app output; their contents cannot change the license scan.
  - `.github/ISSUE_TEMPLATE/**`, `.github/PULL_REQUEST_TEMPLATE*`, `.github/agents/**`,
    `.github/dependabot.yml` and `.run/**`.
- Markdown is matched by documentation convention only, not by extension, so a markdown test fixture
  still runs the gate. Everything else counts as code: `src/`, `tests/`, `Plugins/`, `tools/`,
  `samples/`, project and solution files, workflow changes, `.editorconfig`, and assets such as
  images, `.axaml` and `.resx` files.
- Unknown paths are treated as code (fail open), and an unreachable comparison base (for example
  after a force push) runs the full gate instead of skipping it.
- `schedule` and `workflow_dispatch` runs always execute the full gate.

`style`, `build-test` and `license-compliance` are gated with a job-level `if`. A skipped job
reports a success status, so the required `License Compliance` check still resolves on docs-only
pull requests. This is why the gate lives on jobs instead of the trigger: workflow-level
`paths`/`paths-ignore` filters leave required checks pending and block the merge.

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
