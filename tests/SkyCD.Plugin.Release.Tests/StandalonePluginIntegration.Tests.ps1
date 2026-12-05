$ErrorActionPreference = 'Stop'
$root = Join-Path ([IO.Path]::GetTempPath()) "skycd-host-fixture-$([Guid]::NewGuid())"
$hostRoot = Join-Path $root 'host'
$suite = Join-Path $hostRoot 'tests/Host.Tests'
$pluginId = 'SkyCD.Plugin.Feature.TestFixture'
$plugin = Join-Path $root "plugin/$pluginId"
$project = Join-Path $plugin "$pluginId.csproj"
$marker = '[Trait("HostPlugin", "{0}")]' -f $pluginId
$projectXml = '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>'
$testProject = @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.11.0" />
    <PackageReference Include="xunit" Version="2.9.3" />
    <PackageReference Include="xunit.runner.visualstudio" Version="4.0.1" />
    {0}
  </ItemGroup>
</Project>
'@
$testCode = @'
using Xunit;
public class HostTests
{{
    [Fact]
    {0}
    public void UsesTheStandalonePlugin() => Assert.Equal(42, Plugin.Value);
}}
'@

function Invoke-Gate($expectedMessage) {
    $runner = Join-Path $PSScriptRoot '../../tools/scripts/ci/test-standalone-plugin.ps1'
    $output = & pwsh -NoProfile -File $runner -PluginProject $project -HostRoot $hostRoot 2>&1 | Out-String
    if ($expectedMessage) {
        if ($LASTEXITCODE -eq 0 -or $output -notlike "*$expectedMessage*") { throw $output }
    } elseif ($LASTEXITCODE -ne 0) {
        throw $output
    }
}

try {
    $bundled = Join-Path $hostRoot "Plugins/$pluginId"
    New-Item -ItemType Directory -Force $suite, $bundled, $plugin | Out-Null
    Copy-Item "$PSScriptRoot/../StandalonePluginReference.targets" "$hostRoot/tests"
    Copy-Item "$PSScriptRoot/../../Directory.Build.targets" $hostRoot
    git -C $hostRoot init --quiet
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    "bin/`nobj/" | Set-Content "$hostRoot/.gitignore"
    $projectXml | Set-Content $project
    $projectXml | Set-Content "$bundled/$pluginId.csproj"
    'public static class Plugin { public const int Value = 42; }' | Set-Content "$plugin/Plugin.cs"
    $testCode -f $marker | Set-Content "$suite/HostTests.cs"

    # Bootstrap from a bundled reference. Its project intentionally lacks the tested type.
    $testProject -f "<ProjectReference Include=`"../../Plugins/$pluginId/$pluginId.csproj`" />" |
        Set-Content "$suite/Host.Tests.csproj"
    Invoke-Gate

    # After cutover the package reference is replaced before NuGet tries to fetch it.
    $testProject -f "<PackageReference Include=`"$pluginId`" Version=`"[0.0.1]`" />" |
        Set-Content "$suite/Host.Tests.csproj"
    Invoke-Gate

    $testCode -f "// $marker" | Set-Content "$suite/HostTests.cs"
    Invoke-Gate 'No host integration tests passed'

    ($testCode -f $marker).Replace('[Fact]', '[Fact(Skip = "Unavailable on this runner")]') |
        Set-Content "$suite/HostTests.cs"
    Invoke-Gate 'No host integration tests passed'

    $testCode -f '' | Set-Content "$suite/HostTests.cs"
    Invoke-Gate 'No SkyCD host integration tests declare'

    $testCode -f $marker | Set-Content "$suite/HostTests.cs"
    'public static class Plugin { public const int Value = 0; }' | Set-Content "$plugin/Plugin.cs"
    Invoke-Gate 'Expected: 42'
}
finally {
    if (Test-Path -LiteralPath $root) { Remove-Item -Recurse -Force -LiteralPath $root }
}

# The final probe intentionally returns a native failure code.
exit 0
