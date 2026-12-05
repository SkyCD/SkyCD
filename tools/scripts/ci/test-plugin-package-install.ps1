[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $PackageDirectory
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$packages = @(Get-ChildItem -LiteralPath $PackageDirectory -File -Filter '*.nupkg')
if ($packages.Count -ne 1) { throw "Expected one selected plugin package in '$PackageDirectory'." }

$env:SKYCD_RELEASE_PLUGIN_PACKAGE = $packages[0].FullName
Push-Location $root
$results = Join-Path ([IO.Path]::GetTempPath()) "skycd-install-test-$([Guid]::NewGuid())"
try {
    $env:SKYCD_RELEASE_HOST_VERSION = dotnet msbuild src/SkyCD.App/SkyCD.App.csproj -getProperty:Version
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    dotnet test tests/SkyCD.Plugin.Runtime.Tests --configuration Release `
        --filter 'FullyQualifiedName=SkyCD.Plugin.Runtime.Tests.Installation.StandalonePackageTests.ReleasePackageInstallsInTheHost' `
        --results-directory $results --logger 'trx;LogFileName=install.trx'
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    [xml] $report = Get-Content -Raw -LiteralPath (Join-Path $results 'install.trx')
    if ([int] $report.TestRun.ResultSummary.Counters.passed -ne 1) {
        throw 'The packaged plugin installation test did not pass.'
    }
}
finally {
    Pop-Location
    if (Test-Path -LiteralPath $results) { Remove-Item -Recurse -Force -LiteralPath $results }
}
