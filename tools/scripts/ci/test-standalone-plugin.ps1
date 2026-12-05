[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $PluginProject,

    [string] $HostRoot = (Join-Path $PSScriptRoot '../../..')
)

$ErrorActionPreference = 'Stop'
$pluginPath = (Resolve-Path -LiteralPath $PluginProject).Path
$pluginId = [IO.Path]::GetFileNameWithoutExtension($pluginPath)
if ([IO.Path]::GetExtension($pluginPath) -ne '.csproj' -or $pluginId -notmatch '^SkyCD\.Plugin\.[\w.]+$') {
    throw "Expected a SkyCD plugin project, got '$pluginPath'."
}

$hostPath = (Resolve-Path -LiteralPath $HostRoot).Path
# Test authors opt a class or method in with one literal xUnit trait. Discover the
# owning projects without building unrelated host suites, then let VSTest filter.
$trait = '[Trait("HostPlugin", "{0}")]' -f $pluginId
$sources = @(git -C $hostPath grep --untracked -l -F $trait -- 'tests/**/*.cs')
if ($LASTEXITCODE -eq 1) {
    throw "No SkyCD host integration tests declare $trait."
}
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$suites = @($sources | ForEach-Object { ($_ -split '/')[1] } | Sort-Object -Unique)

$properties = @(
    "-p:SkyCdStandalonePluginId=$pluginId"
    "-p:SkyCdStandalonePluginProject=$pluginPath"
    "-p:SkyCDHostRoot=$hostPath"
    "-p:NuGetLockFilePath=obj/standalone-plugin.packages.lock.json"
)
$contractsId = "$pluginId.Contracts"
$contractsProject = Join-Path (Split-Path (Split-Path $pluginPath -Parent) -Parent) "$contractsId/$contractsId.csproj"
$hasContracts = Test-Path -LiteralPath $contractsProject -PathType Leaf
if ($hasContracts) {
    $properties += "-p:SkyCdStandaloneContractsId=$contractsId"
    $properties += "-p:SkyCdStandaloneContractsProject=$contractsProject"
}

# Read NuGet's resolved library paths so a suite cannot pass against a published
# package or a bundled project if its source substitution stopped working.
function Assert-SourceReference($assets, $suiteDirectory, $id, $expectedPath) {
    $libraries = @($assets.libraries.GetEnumerator() | Where-Object { ($_.Key -split '/')[0] -eq $id })
    if ($libraries.Count -ne 1 -or $libraries[0].Value.type -ne 'project' -or
        [IO.Path]::GetFullPath($libraries[0].Value.msbuildProject, $suiteDirectory) -ne $expectedPath) {
        throw "The host test project '$suiteDirectory' did not resolve '$id' from '$expectedPath'."
    }
}

$results = Join-Path ([IO.Path]::GetTempPath()) "skycd-host-tests-$([Guid]::NewGuid())"
Push-Location $hostPath
try {
    foreach ($suite in $suites) {
        $suiteDirectory = Join-Path $hostPath "tests/$suite"
        $project = Join-Path $suiteDirectory "$suite.csproj"
        dotnet restore $project @properties --force-evaluate
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

        $assets = Get-Content -Raw -LiteralPath (Join-Path $suiteDirectory 'obj/project.assets.json') | ConvertFrom-Json -AsHashtable
        Assert-SourceReference $assets $suiteDirectory $pluginId $pluginPath
        if ($hasContracts) {
            Assert-SourceReference $assets $suiteDirectory $contractsId $contractsProject
        }

        dotnet test $project @properties --configuration Release --no-restore --filter "HostPlugin=$pluginId" `
            --results-directory $results --logger "trx;LogFileName=$suite.trx"
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

        [xml] $report = Get-Content -Raw -LiteralPath (Join-Path $results "$suite.trx")
        $counts = $report.TestRun.ResultSummary.Counters
        if ([int] $counts.passed -eq 0 -or $counts.passed -ne $counts.total) {
            throw "Expected all host integration tests for '$pluginId' in '$suite' to pass (passed $($counts.passed) of $($counts.total))."
        }
    }
}
finally {
    Pop-Location
    if (Test-Path -LiteralPath $results) { Remove-Item -Recurse -Force -LiteralPath $results }
}
