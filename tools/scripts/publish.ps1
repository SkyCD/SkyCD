param(
    [string]$Configuration = "Release",
    [string]$OutputRoot = "artifacts/publish"
)

$ErrorActionPreference = "Stop"

$targets = @(
    @{ Runtime = "win-x64"; SelfContained = "false" },
    @{ Runtime = "linux-x64"; SelfContained = "false" },
    @{ Runtime = "osx-x64"; SelfContained = "false" }
)

foreach ($target in $targets) {
    $runtime = $target.Runtime
    $output = Join-Path $OutputRoot $runtime

    if ($runtime -like "osx-*") {
        $output = Join-Path $output "SkyCD.app/Contents/MacOS"
    }

    dotnet publish src/SkyCD.App/SkyCD.App.csproj `
        --configuration $Configuration `
        --runtime $runtime `
        --self-contained $target.SelfContained `
        --output $output

    $publishExitCode = $LASTEXITCODE
    if ($publishExitCode -ne 0) {
        [Console]::Error.WriteLine("dotnet publish failed for runtime '$runtime' with exit code $publishExitCode.")
        exit $publishExitCode
    }

    if ($runtime -like "osx-*") {
        Copy-Item src/SkyCD.App/Packaging/Info.plist (Split-Path -Parent $output)
    }
    elseif ($runtime -like "linux-*") {
        Copy-Item src/SkyCD.App/Packaging/SkyCD.App.desktop $output
    }
}

Write-Host "Publish artifacts created under $OutputRoot"
