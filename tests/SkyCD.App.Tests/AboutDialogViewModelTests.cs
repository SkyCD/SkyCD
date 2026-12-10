using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using SkyCD.Formatting;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public class AboutDialogViewModelTests
{
    [Fact]
    public void CreateFromMainAssembly_InitializesFromAssemblyMetadata()
    {
        var assembly = typeof(AboutDialogViewModelTests).Assembly;
        var expectedProduct = assembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product
                              ?? assembly.GetName().Name
                              ?? "SkyCD";
        var expectedVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                              ?? assembly.GetName().Version?.ToString(3)
                              ?? "0.0.0";

        var vm = AboutDialogViewModel.CreateFromMainAssembly(assembly);

        Assert.Equal(expectedProduct, vm.ProductName);
        Assert.Equal(expectedVersion, vm.Version);
        Assert.NotNull(vm.Website);
    }

    [Fact]
    public void Constructor_InitializesWithCustomValues()
    {
        using var workspace = new TestWorkspace();
        var vm = new AboutDialogViewModel(
            "MyApp",
            "1.2.3",
            "https://example.com",
            loadedAssemblies: [typeof(string).Assembly],
            baseDirectory: workspace.Root);

        Assert.Equal("MyApp", vm.ProductName);
        Assert.Equal("1.2.3", vm.Version);
        Assert.Equal("https://example.com", vm.Website);
    }

    [Fact]
    public void DialogAccepted_DefaultsToFalse()
    {
        var vm = new AboutDialogViewModel();

        Assert.False(vm.DialogAccepted);
    }

    [Theory]
    [InlineData("3.0.0+abcdef", "3.0.0")]
    [InlineData("3.0.0-rc.1+abcdef", "3.0.0-rc.1")]
    [InlineData("3.0.0-rc.1", "3.0.0-rc.1")]
    public void DisplayVersion_OmitsBuildMetadataButKeepsFullVersion(string version, string expected)
    {
        var vm = new AboutDialogViewModel("SkyCD", version, "");

        Assert.Equal(expected, vm.DisplayVersion);
        Assert.Equal(version, vm.Version);
        Assert.Contains(vm.BuildGroup.Facts, fact => fact.Value == version);
    }

    [Fact]
    public void ConfirmCommand_SetsDialogAcceptedTrue()
    {
        using var workspace = new TestWorkspace();
        var vm = new AboutDialogViewModel(
            "SkyCD",
            "3.0.0",
            "https://github.com/SkyCD/SkyCD",
            loadedAssemblies: [typeof(string).Assembly],
            baseDirectory: workspace.Root);

        vm.ConfirmCommand.Execute(null);

        Assert.True(vm.DialogAccepted);
    }

    [Fact]
    public void ThanksCredits_MirrorsTheYamlCatalogWithLocalizedDescriptions()
    {
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        localization.SetCulture(CultureInfo.GetCultureInfo("en"));
        try
        {
            var vm = new AboutDialogViewModel("SkyCD", "3.0.0", "");

            Assert.Equal(5, vm.ThanksCredits.Count);
            Assert.Equal(
                ["Freeware-base.de", "SourceForge.net", "Softpedia", "GBiT", "doc. V. Slivickas"],
                vm.ThanksCredits.Select(credit => credit.Name).ToArray());
            Assert.True(vm.ThanksCredits[0].HasUrl);
            Assert.False(vm.ThanksCredits[0].HasNoUrl);
            Assert.False(vm.ThanksCredits[3].HasUrl);
            Assert.True(vm.ThanksCredits[3].HasNoUrl);
            Assert.All(vm.ThanksCredits, credit => Assert.False(string.IsNullOrWhiteSpace(credit.Description)));
        }
        finally
        {
            localization.SetCulture(previousCulture);
        }
    }

    [Fact]
    public void ThanksCredits_ReLocalize_WhenTheCultureChanges()
    {
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        localization.SetCulture(CultureInfo.GetCultureInfo("en"));
        var vm = new AboutDialogViewModel("SkyCD", "3.0.0", "");
        try
        {
            var english = vm.ThanksCredits[0].Description;

            localization.SetCulture(CultureInfo.GetCultureInfo("lt"));
            var lithuanian = vm.ThanksCredits[0].Description;

            Assert.NotEqual(english, lithuanian);
            Assert.Equal("Freeware-base.de", vm.ThanksCredits[0].Name);
        }
        finally
        {
            localization.SetCulture(previousCulture);
        }
    }

    [Fact]
    public void Constructor_UsesLicenseFallback_WhenLicenseFileIsMissing()
    {
        using var workspace = new TestWorkspace();
        var baseDirectory = workspace.CreateDirectory("app");
        var expectedMarkdownPath = Path.Combine(baseDirectory, "LICENSE.md");
        var expectedPlainPath = Path.Combine(baseDirectory, "LICENSE");

        var vm = new AboutDialogViewModel(
            "SkyCD",
            "3.0.0",
            "https://github.com/SkyCD/SkyCD",
            loadedAssemblies: [typeof(string).Assembly],
            baseDirectory: baseDirectory);

        Assert.Equal(expectedMarkdownPath, vm.LicensePath);
        Assert.Equal($"Not found. Expected at: {expectedMarkdownPath} or {expectedPlainPath}", vm.LicenseText);
    }

    [Fact]
    public void BuildOutput_ContainsProjectLicenseForAboutDialog()
    {
        var licensePath = Path.Combine(AppContext.BaseDirectory, "LICENSE");

        Assert.True(File.Exists(licensePath), $"Missing project license: {licensePath}");
        Assert.Equal(File.ReadAllText(licensePath), AboutDialogViewModel.LoadLicenseText(AppContext.BaseDirectory));
        Assert.NotEmpty(File.ReadAllText(licensePath));
    }

    [Fact]
    public void Constructor_LoadsLicense_FromParentDirectoryPlainLicenseFile()
    {
        using var workspace = new TestWorkspace();
        var childDirectory = workspace.CreateDirectory(Path.Combine("app", "bin", "Debug", "net10.0"));

        var licensePath = workspace.CreateFile(Path.Combine("app", "LICENSE"), "Test License Content");

        var vm = new AboutDialogViewModel(
            "SkyCD",
            "3.0.0",
            "https://github.com/SkyCD/SkyCD",
            loadedAssemblies: [typeof(string).Assembly],
            baseDirectory: childDirectory);

        Assert.Equal(licensePath, vm.LicensePath);
        Assert.Equal("Test License Content", vm.LicenseText);
    }

    [Fact]
    public void Constructor_PopulatesLoadedAssembliesContract()
    {
        using var workspace = new TestWorkspace();
        var assemblies = new[]
        {
            typeof(string).Assembly,
            typeof(AboutDialogViewModel).Assembly
        };

        var vm = new AboutDialogViewModel(
            "SkyCD",
            "3.0.0",
            "https://github.com/SkyCD/SkyCD",
            loadedAssemblies: assemblies,
            baseDirectory: workspace.Root);

        Assert.Equal(2, vm.LoadedAssemblies.Count);
        Assert.All(vm.LoadedAssemblies, entry =>
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.Name));
            Assert.False(string.IsNullOrWhiteSpace(entry.Version));
        });
    }

    [Fact]
    public void FilteredAssemblies_InitiallyShowsTheFullList()
    {
        using var workspace = new TestWorkspace();
        var vm = new AboutDialogViewModel(
            "SkyCD",
            "3.0.0",
            "https://github.com/SkyCD/SkyCD",
            loadedAssemblies: [typeof(string).Assembly, typeof(AboutDialogViewModel).Assembly],
            baseDirectory: workspace.Root);

        Assert.Equal(vm.LoadedAssemblies.Count, vm.FilteredAssemblies.Count);
        Assert.False(vm.ShowAssembliesEmptyState);
    }

    [Theory]
    [InlineData("presentation")]
    [InlineData("PRESENTATION")]
    public void AssemblyFilterText_FiltersByNameCaseInsensitive(string filter)
    {
        using var workspace = new TestWorkspace();
        var vm = new AboutDialogViewModel(
            "SkyCD",
            "3.0.0",
            "https://github.com/SkyCD/SkyCD",
            loadedAssemblies: [typeof(string).Assembly, typeof(AboutDialogViewModel).Assembly],
            baseDirectory: workspace.Root);

        vm.AssemblyFilterText = filter;

        var filtered = Assert.Single(vm.FilteredAssemblies);
        Assert.Equal(typeof(AboutDialogViewModel).Assembly.GetName().Name, filtered.Name);
        Assert.False(vm.ShowAssembliesEmptyState);
        Assert.Equal(2, vm.LoadedAssemblies.Count);
    }

    [Fact]
    public void AssemblyFilterText_NoMatch_ShowsEmptyState()
    {
        using var workspace = new TestWorkspace();
        var vm = new AboutDialogViewModel(
            "SkyCD",
            "3.0.0",
            "https://github.com/SkyCD/SkyCD",
            loadedAssemblies: [typeof(string).Assembly, typeof(AboutDialogViewModel).Assembly],
            baseDirectory: workspace.Root);

        vm.AssemblyFilterText = "zzz-no-such-assembly";

        Assert.Empty(vm.FilteredAssemblies);
        Assert.True(vm.ShowAssembliesEmptyState);
    }

    [Fact]
    public void AssemblyFilterText_Cleared_RestoresTheFullList()
    {
        using var workspace = new TestWorkspace();
        var vm = new AboutDialogViewModel(
            "SkyCD",
            "3.0.0",
            "https://github.com/SkyCD/SkyCD",
            loadedAssemblies: [typeof(string).Assembly, typeof(AboutDialogViewModel).Assembly],
            baseDirectory: workspace.Root);

        vm.AssemblyFilterText = "presentation";
        vm.AssemblyFilterText = string.Empty;

        Assert.Equal(vm.LoadedAssemblies.Count, vm.FilteredAssemblies.Count);
        Assert.Equal(2, vm.FilteredAssemblies.Count);
        Assert.False(vm.ShowAssembliesEmptyState);
    }

    [Fact]
    public void SelectedTabKey_DefaultsToTheOverviewTab()
    {
        var vm = new AboutDialogViewModel();

        Assert.Equal(AboutDialogViewModel.AboutStoryTabKey, vm.SelectedTabKey);
        Assert.Equal(0, vm.SelectedTabIndex);
    }

    [Theory]
    [InlineData(AboutDialogViewModel.AboutStoryTabKey, 0)]
    [InlineData(AboutDialogViewModel.ThanksTabKey, 1)]
    [InlineData(AboutDialogViewModel.SystemInfoTabKey, 2)]
    [InlineData(AboutDialogViewModel.LoadedAssembliesTabKey, 3)]
    [InlineData(AboutDialogViewModel.ProjectLicenseTabKey, 4)]
    public void RestoreSelectedTab_RestoresStoredKey(string tabKey, int expectedIndex)
    {
        var vm = new AboutDialogViewModel();

        vm.RestoreSelectedTab(tabKey);

        Assert.Equal(expectedIndex, vm.SelectedTabIndex);
        Assert.Equal(tabKey, vm.SelectedTabKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("unknown-tab")]
    public void RestoreSelectedTab_FallsBackToDefault_WhenNothingUsableIsStored(string? tabKey)
    {
        var vm = new AboutDialogViewModel();

        vm.RestoreSelectedTab(tabKey);

        Assert.Equal(AboutDialogViewModel.AboutStoryTabKey, vm.SelectedTabKey);
    }

    [Fact]
    public void SelectedTabKey_TracksTabChanges()
    {
        var vm = new AboutDialogViewModel();

        vm.SelectedTabIndex = 1;

        Assert.Equal(AboutDialogViewModel.ThanksTabKey, vm.SelectedTabKey);

        vm.SelectedTabIndex = 2;

        Assert.Equal(AboutDialogViewModel.SystemInfoTabKey, vm.SelectedTabKey);
    }

    [Theory]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1.0 KB")]
    [InlineData(1048576, "1.0 MB")]
    public void FormatBytes_ReturnsExpectedText(long bytes, string expected)
    {
        Assert.Equal(expected, SizeFormatting.FormatAboutDialogBytes(bytes));
    }

    [Theory]
    [InlineData(0, 0, 0, 3, "3 seconds")]
    [InlineData(0, 0, 2, 5, "2 minutes 5 seconds")]
    [InlineData(0, 1, 4, 9, "1 hour 4 minutes 9 seconds")]
    [InlineData(2, 7, 30, 12, "2 days 7 hours 30 minutes")]
    public void FormatFriendlyTime_ReturnsExpectedText(int days, int hours, int minutes, int seconds, string expected)
    {
        var duration = TimeSpan.FromDays(days) + TimeSpan.FromHours(hours) + TimeSpan.FromMinutes(minutes) +
                       TimeSpan.FromSeconds(seconds);

        Assert.Equal(expected, TimeFormatting.FormatAboutDialogDuration(duration));
    }
}
