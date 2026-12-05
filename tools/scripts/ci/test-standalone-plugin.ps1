[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $PluginProject
)

$ErrorActionPreference = 'Stop'
$pluginPath = (Resolve-Path -LiteralPath $PluginProject).Path
$pluginId = [IO.Path]::GetFileNameWithoutExtension($pluginPath)
$hostFilters = @{
    'SkyCD.Plugin.Sample.Config' = 'SampleConfigurationPluginTests'
    'SkyCD.Plugin.Sample.Menu' = 'SampleMenuPluginTests'
    'SkyCD.Plugin.Sample.Modal' = 'SampleModalPluginTests'
    'SkyCD.Plugin.Feature.WebBrowser' = 'WebBrowserMenuPluginTests'
    'SkyCD.Plugin.Feature.Split' = 'SplitWindowTests|FullyQualifiedName~SplitPickerLifecycleTests'
    'SkyCD.Plugin.Feature.Translation' = 'TranslationIntegrationTests'
    'SkyCD.Plugin.Metadata.MusicBrainz' = 'MusicBrainzPageExplainsMediaMetadataNetworkAndDependency'
    'SkyCD.Plugin.Metadata.OpenLibrary' = 'OpenLibraryPageExplainsMediaMetadataNetworkAndDependency'
    'SkyCD.Plugin.Metadata.MimeTypeDetect' = 'MediaMimeType'
    'SkyCD.Plugin.Metadata.OpenSubtitles' = 'OpenSubtitles|FullyQualifiedName~VideoIdentification'
    'SkyCD.Plugin.FileFormat.Access.Export' = 'AccessListExportTests|FullyQualifiedName~ExportFormatTests'
    'SkyCD.Plugin.FileFormat.Csv.Export' = 'ExportFormatTests|FullyQualifiedName~CsvContentsStateRoundTripTests'
    'SkyCD.Plugin.FileFormat.Json.Export' = 'ExportFormatTests|FullyQualifiedName~FileFormatCompatibilityTests|FullyQualifiedName~NativeJson'
    'SkyCD.Plugin.FileFormat.Toml.Export' = 'ExportFormatTests'
    'SkyCD.Plugin.FileFormat.Yaml.Export' = 'ExportFormatTests'
    'SkyCD.Plugin.InternetSource.Ftp' = 'FtpCatalogTransportTests|FullyQualifiedName~FtpsCatalogTransportTests|FullyQualifiedName~FtpTraversalResilienceTests|FullyQualifiedName~FtpRemoteListingMapperTests|FullyQualifiedName~SftpCatalogProviderTests|FullyQualifiedName~SftpCatalogTransportTests|FullyQualifiedName~SftpHostKeyStoreTests|FullyQualifiedName~RemoteCatalogProviderTests'
    'SkyCD.Plugin.InternetSource.Smb' = 'RemoteCatalogProviderTests'
    'SkyCD.Plugin.InternetSource.WebDav' = 'WebDavCatalogTransportTests|FullyQualifiedName~WebDavRemoteListingMapperTests|FullyQualifiedName~RemoteCatalogProviderTests'
}

if (-not $hostFilters.ContainsKey($pluginId) -or [IO.Path]::GetExtension($pluginPath) -ne '.csproj') {
    throw "No SkyCD host integration tests are mapped to '$pluginPath'."
}

$hostRoot = Resolve-Path (Join-Path $PSScriptRoot '../../..')
$properties = @(
    "-p:SkyCdStandalonePluginId=$pluginId"
    "-p:SkyCdStandalonePluginProject=$pluginPath"
    "-p:SkyCDHostRoot=$hostRoot"
)
# A plugin that owns a plugin-to-plugin contracts package keeps it beside the plugin project as
# <PluginId>.Contracts. Substitute the unpublished contracts package with that project so the host
# and both plugins bind one source copy through the shared host assembly list.
$contractsProject = Join-Path (Split-Path (Split-Path $pluginPath -Parent) -Parent) "$pluginId.Contracts/$pluginId.Contracts.csproj"
if (Test-Path -LiteralPath $contractsProject) {
    $properties += "-p:SkyCdStandaloneContractsId=$pluginId.Contracts"
    $properties += "-p:SkyCdStandaloneContractsProject=$contractsProject"
}
$testProjects = [ordered]@{
    'SkyCD.Plugin.Host.Tests' = $hostFilters[$pluginId]
}
if ($pluginId.StartsWith('SkyCD.Plugin.FileFormat.')) {
    $testProjects.Clear()
    $appTestPlugins = @(
        'SkyCD.Plugin.FileFormat.Access.Export'
        'SkyCD.Plugin.FileFormat.Csv.Export'
        'SkyCD.Plugin.FileFormat.Json.Export'
        'SkyCD.Plugin.FileFormat.Toml.Export'
        'SkyCD.Plugin.FileFormat.Yaml.Export'
    )
    $testProject = if ($pluginId -in $appTestPlugins) { 'SkyCD.App.Tests' } else { "$pluginId.Tests" }
    $testProjects[$testProject] = $hostFilters[$pluginId]
}
if ($pluginId -eq 'SkyCD.Plugin.Sample.Config') {
    $testProjects['SkyCD.UI.Tests'] = 'PluginOptionsTests'
}
if ($pluginId -eq 'SkyCD.Plugin.Feature.Translation') {
    $testProjects.Clear()
    $testProjects['SkyCD.Plugin.Feature.GenDesc.Tests'] = $hostFilters[$pluginId]
    $testProjects['SkyCD.UI.Tests'] = 'TranslationOptionsTests'
}
if ($pluginId -in @('SkyCD.Plugin.Metadata.MusicBrainz', 'SkyCD.Plugin.Metadata.OpenLibrary')) {
    $testProjects.Clear()
    $testProjects['SkyCD.UI.Tests'] = $hostFilters[$pluginId]
}
if ($pluginId -eq 'SkyCD.Plugin.Metadata.MimeTypeDetect') {
    $testProjects.Clear()
    $testProjects['SkyCD.App.Tests'] = $hostFilters[$pluginId]
}
if ($pluginId -eq 'SkyCD.Plugin.Metadata.OpenSubtitles') {
    $testProjects.Clear()
    $testProjects['SkyCD.App.Tests'] = $hostFilters[$pluginId]
    $testProjects['SkyCD.UI.Tests'] = 'OpenSubtitlesOptionsTests'
}
if ($pluginId -eq 'SkyCD.Plugin.InternetSource.Ftp') {
    $testProjects['SkyCD.UI.Tests'] = 'SelectingProtocolAddsTheFieldsFromItsConnector'
}
if ($pluginId -eq 'SkyCD.Plugin.Feature.Split') {
    $testProjects.Clear()
    $testProjects['SkyCD.App.Tests'] = 'LegacyNetworkSplitTests|FullyQualifiedName~SplitLegacyPathCaseCollisionTests|FullyQualifiedName~ElevatedSplitPublicationTests'
    $testProjects['SkyCD.UI.Tests'] = $hostFilters[$pluginId]
}

foreach ($test in $testProjects.GetEnumerator()) {
    $project = Join-Path $hostRoot "tests/$($test.Key)/$($test.Key).csproj"
    dotnet restore $project @properties --force-evaluate
    if ($LASTEXITCODE) { exit $LASTEXITCODE }

    dotnet test $project @properties --configuration Release --no-restore --filter "FullyQualifiedName~$($test.Value)"
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
