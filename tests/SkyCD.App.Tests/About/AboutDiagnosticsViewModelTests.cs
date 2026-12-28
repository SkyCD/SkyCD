using SkyCD.Presentation.Localization;
using System;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using SkyCD.Diagnostics.SystemMetrics;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

/// <summary>
/// Issue #1147: the System info tab shows a diagnostics dashboard built from cheap, read-only
/// host facts. Missing values must be reported as unavailable or omitted, never fabricated.
/// </summary>
public sealed class AboutDiagnosticsViewModelTests
{
    [Fact]
    public void DiagnosticGroups_ExposeBuildRuntimeProcessAndApplication()
    {
        var vm = Create();

        Assert.Equal(LocalizationService.Current.Get(AppUiKeys.SystemInfoBuild), vm.BuildGroup.Title);
        Assert.Equal(LocalizationService.Current.Get(AppUiKeys.SystemInfoRuntime), vm.RuntimeGroup.Title);
        Assert.Equal(LocalizationService.Current.Get(AppUiKeys.SystemInfoProcess), vm.ProcessGroup.Title);
        Assert.Equal(LocalizationService.Current.Get(AppUiKeys.SystemInfoApplication), vm.ApplicationGroup.Title);
    }

    [Fact]
    public void BuildGroup_ShowsInformationalAndHostVersions()
    {
        var vm = Create(new AboutApplicationSnapshot(HostVersion: "3.0.0.0"));

        Assert.Equal("3.0.0+test", Fact(vm.BuildGroup, AppUiKeys.SystemInfoVersion));
        Assert.Equal("3.0.0.0", Fact(vm.BuildGroup, AppUiKeys.SystemInfoHostVersion));
    }

    [Fact]
    public void BuildGroup_ShowsUnavailableWhenHostVersionIsMissing()
    {
        var vm = Create();

        Assert.Equal(
            LocalizationService.Current.Get(AppUiKeys.SystemInfoUnavailable),
            Fact(vm.BuildGroup, AppUiKeys.SystemInfoHostVersion));
    }

    [Fact]
    public void RuntimeGroup_ReportsRequestedSystemInformation()
    {
        var vm = Create();
        vm.ApplySystemInformation(new SystemInformationSnapshot(
            DateTimeOffset.UtcNow, "Test OS", Architecture.Arm64, 13, null));

        Assert.NotEmpty(Fact(vm.RuntimeGroup, AppUiKeys.SystemInfoDotnet));
        Assert.Equal("Test OS", Fact(vm.RuntimeGroup, AppUiKeys.SystemInfoOs));
        Assert.Equal(nameof(Architecture.Arm64), Fact(vm.RuntimeGroup, AppUiKeys.SystemInfoArchitecture));
        Assert.Equal(13.ToString(CultureInfo.CurrentCulture), Fact(vm.RuntimeGroup, AppUiKeys.SystemInfoProcessors));
    }

    [Fact]
    public void SystemMeters_ShowAvailableAndUnavailableReadings()
    {
        var vm = Create();
        var unavailable = LocalizationService.Current.Get(AppUiKeys.SystemInfoUnavailable);
        Assert.Equal(unavailable, vm.CpuUsage);
        Assert.Equal(unavailable, vm.SystemMemoryUsage);

        vm.ApplyMetrics(new SystemMetricsSample(DateTimeOffset.UtcNow, 0.25, 1024, 2048));
        Assert.Equal(25, vm.CpuPercent);
        Assert.Equal(50, vm.MemoryPercent);
        Assert.NotEqual(unavailable, vm.SystemMemoryUsage);

        vm.ApplyMetrics(new SystemMetricsSample(DateTimeOffset.UtcNow, null, null, null));
        Assert.Equal(unavailable, vm.CpuUsage);
        Assert.Equal(unavailable, vm.SystemMemoryUsage);
    }

    [Fact]
    public void ProcessGroup_ReportsMemoryHandlesGcAndUptime()
    {
        var vm = Create();
        var facts = vm.ProcessGroup.Facts;

        foreach (var key in new[]
                 {
                     AppUiKeys.SystemInfoWorkingSet,
                     AppUiKeys.SystemInfoManagedHeap,
                     AppUiKeys.SystemInfoHandles,
                     AppUiKeys.SystemInfoGcCollections,
                     AppUiKeys.Uptime
                 })
        {
            Assert.NotEmpty(Fact(vm.ProcessGroup, key));
        }

        Assert.Contains(" / ", Fact(vm.ProcessGroup, AppUiKeys.SystemInfoHandles), StringComparison.Ordinal);
        Assert.Equal(5, facts.Count);
    }

    [Fact]
    public void ApplicationGroup_IncludesLoadedAssembliesAndPluginCounts()
    {
        var vm = Create(new AboutApplicationSnapshot(LoadedPluginCount: 4, EnabledPluginCount: 3));

        Assert.Equal("1", Fact(vm.ApplicationGroup, AppUiKeys.LoadedAssemblies));
        Assert.Equal("4 / 3", Fact(vm.ApplicationGroup, AppUiKeys.SystemInfoPlugins));
    }

    [Fact]
    public void ApplicationGroup_OmitsPluginCountsWhenOnlyOneCountIsKnown()
    {
        var vm = Create(new AboutApplicationSnapshot(LoadedPluginCount: 4));

        Assert.DoesNotContain(vm.ApplicationGroup.Facts,
            fact => fact.Label == LocalizationService.Current.Get(AppUiKeys.SystemInfoPlugins));
    }

    [Fact]
    public void ApplicationGroup_IncludesCatalogNameAndEntryCountWhenOpen()
    {
        var vm = Create(new AboutApplicationSnapshot(CatalogName: "media.scd", CatalogEntryCount: 1234));

        Assert.Equal("media.scd", Fact(vm.ApplicationGroup, AppUiKeys.SystemInfoCatalog));
        Assert.Equal(1234.ToString("N0", CultureInfo.CurrentCulture),
            Fact(vm.ApplicationGroup, AppUiKeys.SystemInfoCatalogEntries));
    }

    [Fact]
    public void ApplicationGroup_UpdatesWhenCatalogCountArrives()
    {
        var vm = Create(new AboutApplicationSnapshot(CatalogName: "media.scd"));
        var notified = false;
        vm.PropertyChanged += (_, e) => notified |= e.PropertyName == nameof(vm.ApplicationGroup);

        vm.SetCatalogEntryCount(1234);

        Assert.True(notified);
        Assert.Equal("media.scd", Fact(vm.ApplicationGroup, AppUiKeys.SystemInfoCatalog));
        Assert.Equal(1234.ToString("N0", CultureInfo.CurrentCulture),
            Fact(vm.ApplicationGroup, AppUiKeys.SystemInfoCatalogEntries));
    }

    [Fact]
    public void ApplicationGroup_UsesUntitledNameForUnnamedCatalog()
    {
        var vm = Create(new AboutApplicationSnapshot(CatalogEntryCount: 0));

        Assert.Equal(LocalizationService.Current.Get(AppUiKeys.SystemInfoCatalogUntitled),
            Fact(vm.ApplicationGroup, AppUiKeys.SystemInfoCatalog));
    }

    [Fact]
    public void ApplicationGroup_OmitsCatalogFactsWhenNoCatalogIsOpen()
    {
        var vm = Create();

        Assert.DoesNotContain(vm.ApplicationGroup.Facts,
            fact => fact.Label == LocalizationService.Current.Get(AppUiKeys.SystemInfoCatalog));
        Assert.DoesNotContain(vm.ApplicationGroup.Facts,
            fact => fact.Label == LocalizationService.Current.Get(AppUiKeys.SystemInfoCatalogEntries));
    }

    [Fact]
    public void SystemInfoKeys_AreTranslatedInBothShippedLanguagePacks()
    {
        var service = new LocalizationService();
        var keys = typeof(AppUiKeys).GetFields()
            .Where(field => field.IsLiteral && field.Name.StartsWith("SystemInfo", StringComparison.Ordinal))
            .Select(field => (string)field.GetRawConstantValue()!);

        foreach (var key in keys)
        {
            var english = service.Get(key, CultureInfo.GetCultureInfo("en"));
            var lithuanian = service.Get(key, CultureInfo.GetCultureInfo("lt"));
            Assert.NotEqual(key, english);
            Assert.NotEqual(key, lithuanian);
        }
    }

    private static AboutDialogViewModel Create(AboutApplicationSnapshot? snapshot = null) =>
        new(
            "SkyCD",
            "3.0.0+test",
            "https://github.com/SkyCD/SkyCD",
            loadedAssemblies: [typeof(string).Assembly],
            baseDirectory: AppContext.BaseDirectory,
            applicationSnapshot: snapshot);

    private static string Fact(AboutDiagnosticGroup group, string key)
    {
        var label = LocalizationService.Current.Get(key);
        return Assert.Single(group.Facts, fact => fact.Label == label).Value;
    }
}
