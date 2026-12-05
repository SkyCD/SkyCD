using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class HiddenSystemPolicySelectionTests
{
    [Fact]
    public void Options_OfferOnlyTheSkipChoicesStartingEmpty()
    {
        var vm = new OptionsDialogViewModel(["English"]);

        Assert.Equal(3, vm.HiddenSystemPolicyOptions.Count);
        Assert.DoesNotContain(vm.HiddenSystemPolicyOptions, option =>
            option.Equals("Include", System.StringComparison.OrdinalIgnoreCase));
        Assert.Equal(-1, vm.SelectedHiddenSystemPolicyIndex);
        Assert.False(vm.HasHiddenSystemPolicySelection);
        Assert.False(vm.ClearHiddenSystemPolicyCommand.CanExecute(null));
        Assert.Equal("Include", vm.GetScanOptions().HiddenSystemFilePolicy);
    }

    [Theory]
    [InlineData("SkipHidden", 0)]
    [InlineData("SkipSystem", 1)]
    [InlineData("SkipHiddenAndSystem", 2)]
    public void PersistedSkipChoice_SelectsItsOptionAndRoundTrips(string persisted, int expectedIndex)
    {
        var vm = new OptionsDialogViewModel(["English"]);

        vm.SetScanOptions(CreateSettings(persisted));

        Assert.Equal(expectedIndex, vm.SelectedHiddenSystemPolicyIndex);
        Assert.True(vm.HasHiddenSystemPolicySelection);
        Assert.True(vm.ClearHiddenSystemPolicyCommand.CanExecute(null));
        Assert.Equal(persisted, vm.GetScanOptions().HiddenSystemFilePolicy);
    }

    [Theory]
    [InlineData("Include")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Unknown")]
    public void LegacyIncludeOrUnknownValue_LeavesTheSelectionCleared(string? persisted)
    {
        var vm = new OptionsDialogViewModel(["English"]);
        vm.SetScanOptions(CreateSettings("SkipHiddenAndSystem"));

        vm.SetScanOptions(CreateSettings(persisted));

        Assert.Equal(-1, vm.SelectedHiddenSystemPolicyIndex);
        Assert.False(vm.HasHiddenSystemPolicySelection);
        Assert.Equal("Include", vm.GetScanOptions().HiddenSystemFilePolicy);
    }

    [Fact]
    public void ClearCommand_DropsTheSelectionAndPersistsInclude()
    {
        var vm = new OptionsDialogViewModel(["English"]);
        vm.SetScanOptions(CreateSettings("SkipSystem"));

        vm.ClearHiddenSystemPolicyCommand.Execute(null);

        Assert.Equal(-1, vm.SelectedHiddenSystemPolicyIndex);
        Assert.False(vm.HasHiddenSystemPolicySelection);
        Assert.False(vm.ClearHiddenSystemPolicyCommand.CanExecute(null));
        Assert.Equal("Include", vm.GetScanOptions().HiddenSystemFilePolicy);
    }

    [Fact]
    public void SelectingAnOptionAfterClearing_RestoresTheSkipChoice()
    {
        var vm = new OptionsDialogViewModel(["English"]);
        vm.SetScanOptions(CreateSettings("Include"));

        vm.SelectedHiddenSystemPolicyIndex = 2;

        Assert.True(vm.HasHiddenSystemPolicySelection);
        Assert.Equal("SkipHiddenAndSystem", vm.GetScanOptions().HiddenSystemFilePolicy);
    }

    private static ScanSettingsSnapshot CreateSettings(string? hiddenSystemPolicy) => new(
        SkipSymbolicLinks: false,
        HiddenSystemFilePolicy: hiddenSystemPolicy!,
        SkipRecycleBins: false,
        SkipWellKnownSystemFolders: false,
        SkipEmptyFolders: false,
        SkipOnlineOnlyCloudFiles: false,
        IncludeMetadata: false,
        ShowScanErrorsAfterScan: false,
        SaveScanErrorsToComments: false,
        EjectMediaAfterScan: false,
        ActivateMainWindowAfterScan: false,
        PlaySoundAfterScan: false);
}
