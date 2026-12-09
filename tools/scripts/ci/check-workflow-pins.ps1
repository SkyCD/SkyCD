<#
.SYNOPSIS
    Enforces that shared host workflows and the host checkout are referenced by branch.

.DESCRIPTION
    Fails when a workflow file references another SkyCD repository through a commit SHA:
      - `uses: SkyCD/<repo>/.github/workflows/<workflow>.yml@<sha>`;
      - `actions/checkout` with `repository: SkyCD/<repo>` and `ref: <sha>`;
      - a `skycd-ref: <sha>` or `host-ref: <sha>` call input.

    A SHA reference freezes the reusable workflow body at that host revision, so a host CI change
    reaches no caller until every repository bumps its pin (SkyCD/SkyCD#2743). Commented lines and
    third-party actions pinned by SHA are ignored.
#>
param(
    [string]$RepositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..\..")).Path,
    [string]$WorkflowDirectory = ""
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($WorkflowDirectory)) {
    $WorkflowDirectory = Join-Path $RepositoryRoot ".github/workflows"
}

$violations = New-Object System.Collections.Generic.List[string]

function Add-Violation([string]$message) {
    $script:violations.Add($message)
}

$shaValue = "[0-9a-f]{7,40}"
$workflowPin = "^(\s*-?\s*)uses:\s*SkyCD/[\w.-]+/\.github/workflows/[\w.-]+@$shaValue\s*$"
$refInput = "^\s*(skycd-ref|host-ref):\s*$shaValue\s*$"
$checkoutRef = "^\s*ref:\s*$shaValue\s*$"
$orgRepository = "^\s*repository:\s*SkyCD/[\w.-]+\s*$"

function Get-PinViolations([string[]]$lines) {
    $result = New-Object System.Collections.Generic.List[string]

    for ($index = 0; $index -lt $lines.Count; $index++) {
        $line = $lines[$index]
        if ($line.TrimStart().StartsWith("#")) {
            continue
        }

        if ($line -match $checkoutRef) {
            $window = $lines[[Math]::Max(0, $index - 2)..[Math]::Min($lines.Count - 1, $index + 2)]
            if (-not ($window -match $orgRepository)) {
                continue
            }
        }
        elseif (-not ($line -match $workflowPin) -and $line -notmatch $refInput) {
            continue
        }

        $result.Add("line $($index + 1): $($line.Trim())")
    }

    return $result
}

function Invoke-PinSelfTest {
    $cases = @(
        @{ Name = 'workflow-sha'; Expected = 1; Lines = @(
            '    uses: SkyCD/SkyCD/.github/workflows/plugin-release.yml@14007cd9585049edb5ce8aff80c6627669354f94') },
        @{ Name = 'workflow-branch'; Expected = 0; Lines = @(
            '    uses: SkyCD/SkyCD/.github/workflows/plugin-release.yml@main') },
        @{ Name = 'ref-input-sha'; Expected = 1; Lines = @(
            '      skycd-ref: ce5bb8f08177ce0559115b564d1a2481aa880297') },
        @{ Name = 'ref-input-commented'; Expected = 0; Lines = @(
            '      # skycd-ref: ce5bb8f08177ce0559115b564d1a2481aa880297') },
        @{ Name = 'host-checkout-sha'; Expected = 1; Lines = @(
            '      - uses: actions/checkout@v7', '        with:', '          repository: SkyCD/SkyCD',
            '          ref: ce5bb8f08177ce0559115b564d1a2481aa880297', '          path: .host/SkyCD') },
        @{ Name = 'host-checkout-branch'; Expected = 0; Lines = @(
            '      - uses: actions/checkout@v7', '        with:', '          repository: SkyCD/SkyCD', '          ref: main') },
        @{ Name = 'third-party-action-sha'; Expected = 0; Lines = @(
            '      - uses: actions/checkout@08c6903cd8c0fde910a37f88322edcfb5dd907a8') },
        @{ Name = 'expression-input'; Expected = 0; Lines = @('      skycd-ref: ${{ inputs.skycd-ref }}') }
    )

    foreach ($case in $cases) {
        $actual = @(Get-PinViolations -lines $case.Lines).Count
        if ($actual -ne $case.Expected) {
            Add-Violation "Workflow reference self-test '$($case.Name)' expected $($case.Expected) violation(s) but found $actual."
        }
    }
}

Invoke-PinSelfTest

if (-not (Test-Path -LiteralPath $WorkflowDirectory -PathType Container)) {
    Add-Violation "Workflow directory '$WorkflowDirectory' does not exist."
}
else {
    $files = @(Get-ChildItem -LiteralPath $WorkflowDirectory -File |
        Where-Object { $_.Extension -in @(".yml", ".yaml") })

    foreach ($file in $files) {
        $lines = @(Get-Content -LiteralPath $file.FullName)
        foreach ($violation in (Get-PinViolations -lines $lines)) {
            Add-Violation "$($file.Name): $($violation) references the host by commit SHA; reference a branch instead."
        }
    }

    Write-Host "Checked $($files.Count) workflow files for commit-SHA host references."
}

if ($violations.Count -gt 0) {
    Write-Host "Workflow reference violations (SkyCD/SkyCD#2743):" -ForegroundColor Red
    foreach ($violation in $violations) {
        Write-Host "  - $violation" -ForegroundColor Red
    }

    exit 1
}

Write-Host "Workflow reference check passed." -ForegroundColor Green
exit 0
