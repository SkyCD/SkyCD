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
}

Write-Host "Publish artifacts created under $OutputRoot"
