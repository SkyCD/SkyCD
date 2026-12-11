using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;
using Xunit;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.App.Tests;

public class AddToListDialogViewModelTests
{
    private sealed class FakeDriveProvider(IReadOnlyList<MediaDriveInfo> drives) : IMediaDriveProvider
    {
        public event EventHandler? DrivesChanged
        {
            add { }
            remove { }
        }

        public IReadOnlyList<MediaDriveInfo> GetSupportedDrives() => drives;
        public MediaDriveInfo? GetDrive(string drivePathOrName) => drives.FirstOrDefault(d => d.Name == drivePathOrName || d.RootDirectory == drivePathOrName);
    }

    private sealed class DynamicDriveProvider(IReadOnlyList<MediaDriveInfo> initialDrives) : IMediaDriveProvider
    {
        private List<MediaDriveInfo> drives = new(initialDrives);

        public event EventHandler? DrivesChanged;

        public IReadOnlyList<MediaDriveInfo> GetSupportedDrives() => drives;

        public MediaDriveInfo? GetDrive(string drivePathOrName) =>
            drives.FirstOrDefault(d => d.Name == drivePathOrName || d.RootDirectory == drivePathOrName);

        public void SetDrives(IEnumerable<MediaDriveInfo> newDrives, bool raiseEvent = true)
        {
            drives = new List<MediaDriveInfo>(newDrives);
            if (raiseEvent)
            {
                DrivesChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    [Theory]
    [InlineData("TitleOnly", false, AddToListSourceMode.TitleOnly)]
    [InlineData("CaptureSource", true, AddToListSourceMode.Media)]
    [InlineData("CaptureSource", false, AddToListSourceMode.Folder)]
    [InlineData("Media", false, AddToListSourceMode.Folder)]
    public void RestoreSourcePage_UsesRememberedPageOrFirstEnabledPage(
        string page, bool hasDrive, AddToListSourceMode expected)
    {
        var drive = new MediaDriveInfo("D:", "CD_ROM", "D:", DriveType.CDRom, true, 0, 0, 700_000_000);
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider(hasDrive ? [drive] : []));

        vm.RestoreSourcePage(page);

        Assert.Equal(expected, vm.SourceMode);
    }

    [Fact]
    public void MediaSource_RequiresMediaName()
    {
        var drive = new MediaDriveInfo("D:\\", "CD_ROM", "D:\\", DriveType.CDRom, true, 0, 0, 700_000_000);
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider([drive]))
        {
            SourceMode = AddToListSourceMode.Media,
            MediaName = ""
        };

        Assert.False(vm.CanConfirm);
        Assert.Equal("Enter a media name.", vm.ValidationMessage);
    }

    [Fact]
    public void NoDrives_OnOpen_FallsBackToFolder()
    {
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider([]));

        Assert.False(vm.CanUseMedia);
        Assert.Empty(vm.AvailableDrives);
        Assert.True(vm.IsSourceFolder);
        Assert.False(vm.IsSourceMedia);
        Assert.Equal(AddToListSourceMode.Folder, vm.SourceMode);
    }

    [Fact]
    public void NoDrives_SelectSourceMedia_IsIgnored()
    {
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider([]));

        vm.SelectSourceCommand.Execute("Media");

        Assert.False(vm.IsSourceMedia);
        Assert.True(vm.IsSourceFolder);
    }

    [Fact]
    public void NoLocations_LocationPickerIsHiddenEverywhere()
    {
        var drive = new MediaDriveInfo("D:\\", "CD_ROM", "D:\\", DriveType.CDRom, true, 0, 0, 700_000_000);
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider([drive]), AddToListSourceMode.Media);

        Assert.False(vm.HasDefinedLocations);
        Assert.False(vm.IsLocationPickerVisible);
        Assert.False(vm.IsScannedPathNoteVisible);

        vm.SelectSourceCommand.Execute("TitleOnly");

        Assert.False(vm.IsLocationPickerVisible);
    }

    [Fact]
    public void NoLocations_ScannedPathNoteStaysHiddenEverywhere()
    {
        var drive = new MediaDriveInfo("D:\\", "CD_ROM", "D:\\", DriveType.CDRom, true, 0, 0, 700_000_000);
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider([drive]), AddToListSourceMode.Media);

        foreach (var mode in new[] { "Media", "TitleOnly", "Folder", "Internet" })
        {
            vm.SelectSourceCommand.Execute(mode);

            Assert.False(vm.IsLocationPickerVisible);
            Assert.False(vm.IsScannedPathNoteVisible);
        }
    }

    [Fact]
    public void WithLocations_PickerShowsOnlyOnMediaAndTitleOnly()
    {
        var drive = new MediaDriveInfo("D:\\", "CD_ROM", "D:\\", DriveType.CDRom, true, 0, 0, 700_000_000);
        var locations = new[] { new LocationItemViewModel("shelf", "Shelf") };
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider([drive]), AddToListSourceMode.Media, locations);

        Assert.True(vm.HasDefinedLocations);
        Assert.True(vm.IsLocationPickerVisible);
        Assert.False(vm.IsScannedPathNoteVisible);

        vm.SelectSourceCommand.Execute("TitleOnly");
        Assert.True(vm.IsLocationPickerVisible);
        Assert.False(vm.IsScannedPathNoteVisible);

        vm.SelectSourceCommand.Execute("Folder");
        Assert.False(vm.IsLocationPickerVisible);
        Assert.True(vm.IsScannedPathNoteVisible);

        vm.SelectSourceCommand.Execute("Internet");
        Assert.False(vm.IsLocationPickerVisible);
        Assert.True(vm.IsScannedPathNoteVisible);
    }

    [Fact]
    public void SelectingLocation_StoresItsId()
    {
        var drive = new MediaDriveInfo("D:\\", "CD_ROM", "D:\\", DriveType.CDRom, true, 0, 0, 700_000_000);
        var locations = new[] { new LocationItemViewModel("shelf", "Shelf") };
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider([drive]), AddToListSourceMode.Media, locations);

        Assert.Null(vm.SelectedLocationId);

        vm.SelectedLocation = vm.LocationChoices[1];

        Assert.Equal("shelf", vm.SelectedLocationId);

        vm.SelectedLocation = vm.LocationChoices[0];

        Assert.Null(vm.SelectedLocationId);
    }

    [Fact]
    public void RemovingLastDrive_WhileMediaSelected_SwitchesToFolder()
    {
        var driveD = new MediaDriveInfo("D:\\", "CD_ROM", "D:\\", DriveType.CDRom, true, 0, 0, 700_000_000);
        var provider = new DynamicDriveProvider([driveD]);
        using var vm = new AddToListDialogViewModel(provider);
        Assert.True(vm.IsSourceMedia);

        var mediaAvailabilityChanges = 0;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AddToListDialogViewModel.CanUseMedia))
            {
                mediaAvailabilityChanges++;
            }
        };

        provider.SetDrives([]);

        Assert.False(vm.CanUseMedia);
        Assert.False(vm.IsSourceMedia);
        Assert.True(vm.IsSourceFolder);
        Assert.Equal(1, mediaAvailabilityChanges);
    }

    [Fact]
    public void ConnectingDrive_ReenablesMedia_AndKeepsCurrentSource()
    {
        var driveD = new MediaDriveInfo("D:\\", "CD_ROM", "D:\\", DriveType.CDRom, true, 0, 0, 700_000_000);
        var provider = new DynamicDriveProvider([]);
        using var vm = new AddToListDialogViewModel(provider);
        Assert.False(vm.CanUseMedia);
        Assert.True(vm.IsSourceFolder);

        var mediaAvailabilityChanges = 0;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AddToListDialogViewModel.CanUseMedia))
            {
                mediaAvailabilityChanges++;
            }
        };

        provider.SetDrives([driveD]);

        Assert.True(vm.CanUseMedia);
        Assert.True(vm.IsSourceFolder);
        Assert.Equal(1, mediaAvailabilityChanges);

        vm.SelectSourceCommand.Execute("Media");
        Assert.True(vm.IsSourceMedia);
    }

    [Fact]
    public void MediaSource_WithDrives_PopulatesAvailableDrivesAndSelectsFirst()
    {
        var drives = new List<MediaDriveInfo>
        {
            new("D:\\", "AudioCD", "D:\\", DriveType.CDRom, true, 0, 0, 700_000_000, "CDFS"),
            new("E:\\", "USB_DRIVE", "E:\\", DriveType.Removable, true, 1_000_000, 1_000_000, 16_000_000_000, "FAT32")
        };
        var provider = new FakeDriveProvider(drives);
        var vm = new AddToListDialogViewModel(provider);

        Assert.Equal(2, vm.AvailableDrives.Count);
        Assert.NotNull(vm.SelectedDrive);
        Assert.Equal("D:\\", vm.SelectedDrive.Name);
        Assert.Equal("AudioCD", vm.MediaName);
    }

    [Fact]
    public void MediaSource_SelectingDrive_UpdatesMediaNameWhenEmpty()
    {
        var drives = new List<MediaDriveInfo>
        {
            new("D:\\", "Disc1", "D:\\", DriveType.CDRom, true, 0, 0, 700_000_000),
            new("E:\\", "FlashDrive", "E:\\", DriveType.Removable, true, 100, 100, 1000)
        };
        var provider = new FakeDriveProvider(drives);
        var vm = new AddToListDialogViewModel(provider)
        {
            MediaName = ""
        };

        vm.SelectedDrive = drives[1];
        Assert.Equal("FlashDrive", vm.MediaName);
    }

    [Fact]
    public void RefreshDrives_WhenNewDriveAdded_AppendsToAvailableDrivesAndPreservesSelectedDrive()
    {
        var driveD = new MediaDriveInfo("D:\\", "CD_ROM", "D:\\", DriveType.CDRom, true, 0, 0, 700_000_000);
        var driveE = new MediaDriveInfo("E:\\", "USB_DRIVE", "E:\\", DriveType.Removable, true, 1000, 1000, 10000);
        var provider = new DynamicDriveProvider([driveD]);

        using var vm = new AddToListDialogViewModel(provider);
        Assert.Single(vm.AvailableDrives);
        Assert.Equal("D:\\", vm.SelectedDrive?.Name);

        // Plug in new USB drive
        provider.SetDrives([driveD, driveE]);

        Assert.Equal(2, vm.AvailableDrives.Count);
        Assert.Equal("D:\\", vm.SelectedDrive?.Name);
        Assert.Equal("E:\\", vm.AvailableDrives[1].Name);
    }

    [Fact]
    public void RefreshDrives_WhenSelectedDriveRemoved_SelectsRemainingDrive()
    {
        var driveD = new MediaDriveInfo("D:\\", "CD_ROM", "D:\\", DriveType.CDRom, true, 0, 0, 700_000_000);
        var driveE = new MediaDriveInfo("E:\\", "USB_DRIVE", "E:\\", DriveType.Removable, true, 1000, 1000, 10000);
        var provider = new DynamicDriveProvider([driveD, driveE]);

        using var vm = new AddToListDialogViewModel(provider);
        vm.SelectedDrive = vm.AvailableDrives[1]; // Select E:\
        Assert.Equal("E:\\", vm.SelectedDrive.Name);

        // Unplug E:\
        provider.SetDrives([driveD]);

        Assert.Single(vm.AvailableDrives);
        Assert.NotNull(vm.SelectedDrive);
        Assert.Equal("D:\\", vm.SelectedDrive.Name);
    }

    [Fact]
    public void RefreshDrives_WhenAllDrivesRemoved_ClearsSelection()
    {
        var driveD = new MediaDriveInfo("D:\\", "CD_ROM", "D:\\", DriveType.CDRom, true, 0, 0, 700_000_000);
        var provider = new DynamicDriveProvider([driveD]);

        using var vm = new AddToListDialogViewModel(provider);
        Assert.NotNull(vm.SelectedDrive);

        // Unplug all drives
        provider.SetDrives([]);

        Assert.Empty(vm.AvailableDrives);
        Assert.Null(vm.SelectedDrive);
    }

    [Fact]
    public void RefreshDrives_WhenDriveStateChanged_UpdatesDriveInfoInListAndSelectedDrive()
    {
        var driveDInitial = new MediaDriveInfo("D:\\", null, "D:\\", DriveType.CDRom, false, 0, 0, 0);
        var provider = new DynamicDriveProvider([driveDInitial]);

        using var vm = new AddToListDialogViewModel(provider);
        Assert.False(vm.SelectedDrive?.IsReady);
        Assert.Equal("D:", vm.SelectedDrive?.DisplayName);

        // Disc inserted into drive D
        var driveDUpdated = new MediaDriveInfo("D:\\", "InsertedDisc", "D:\\", DriveType.CDRom, true, 0, 0, 650_000_000);
        provider.SetDrives([driveDUpdated]);

        Assert.True(vm.SelectedDrive?.IsReady);
        Assert.Equal("InsertedDisc", vm.SelectedDrive?.VolumeLabel);
        Assert.Equal("D: [InsertedDisc]", vm.SelectedDrive?.DisplayName);
    }

    [Fact]
    public void Dispose_UnsubscribesFromDrivesChangedEvent()
    {
        var driveD = new MediaDriveInfo("D:\\", "CD_ROM", "D:\\", DriveType.CDRom, true, 0, 0, 700_000_000);
        var driveE = new MediaDriveInfo("E:\\", "USB_DRIVE", "E:\\", DriveType.Removable, true, 1000, 1000, 10000);
        var provider = new DynamicDriveProvider([driveD]);

        var vm = new AddToListDialogViewModel(provider);
        Assert.Single(vm.AvailableDrives);

        vm.Dispose();

        provider.SetDrives([driveD, driveE]);
        Assert.Single(vm.AvailableDrives); // Should not have updated after dispose
    }

    [Fact]
    public void ValidMediaFlow_CanConfirmAndAccept()
    {
        var drives = new List<MediaDriveInfo>
        {
            new("D:\\", "MyDisc", "D:\\", DriveType.CDRom, true, 0, 0, 700_000_000)
        };
        var provider = new FakeDriveProvider(drives);
        var vm = new AddToListDialogViewModel(provider)
        {
            SourceMode = AddToListSourceMode.Media,
            MediaName = "MyDisc",
            TargetPlacement = AddToListTargetPlacement.NewMedia
        };

        Assert.True(vm.CanConfirm);
        vm.ConfirmCommand.Execute(null);
        Assert.True(vm.DialogAccepted);
    }

    [Fact]
    public void FolderSource_RequiresFolderPath()
    {
        var vm = new AddToListDialogViewModel
        {
            SourceMode = AddToListSourceMode.Folder,
            SourceValue = ""
        };

        Assert.False(vm.CanConfirm);
        Assert.Equal("Select a folder.", vm.ValidationMessage);
        Assert.Null(vm.FolderPathValidationMessage);
    }

    [Fact]
    public void FolderPathValidationMessage_RefreshesOnlyWhenValidated()
    {
        var folder = new AddToListDialogViewModel
        {
            SourceMode = AddToListSourceMode.Folder,
            SourceValue = ""
        };
        Assert.NotNull(folder.ValidationMessage);
        Assert.Null(folder.FolderPathValidationMessage);

        folder.SourceValue = @"C:\Music";
        Assert.Null(folder.ValidationMessage);
        Assert.Null(folder.FolderPathValidationMessage);

        folder.SourceValue = "";
        Assert.Null(folder.FolderPathValidationMessage);
        folder.ValidateField(AddToListDialogViewModel.ValidationTarget.FolderPath);
        Assert.Equal("Select a folder.", folder.FolderPathValidationMessage);

        folder.SourceValue = @"C:\Music";
        Assert.NotNull(folder.FolderPathValidationMessage);
        folder.ValidateField(AddToListDialogViewModel.ValidationTarget.FolderPath);
        Assert.Null(folder.FolderPathValidationMessage);
    }

    [Fact]
    public void MediaSource_ShowsTheNameErrorUnderTheMediaName()
    {
        var drive = new MediaDriveInfo("D:\\", "CD_ROM", "D:\\", DriveType.CDRom, true, 0, 0, 700_000_000);
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider([drive]))
        {
            SourceMode = AddToListSourceMode.Media,
            MediaName = ""
        };

        vm.ValidateField(AddToListDialogViewModel.ValidationTarget.MediaName);
        Assert.Equal("Enter a media name.", vm.MediaNameValidationMessage);
        Assert.Null(vm.DriveValidationMessage);
    }

    [Fact]
    public void TitleOnlySource_ShowsTheNameErrorUnderTheMediaName()
    {
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider([]), AddToListSourceMode.TitleOnly);

        vm.ValidateField(AddToListDialogViewModel.ValidationTarget.MediaName);
        Assert.Equal("A media name is required.", vm.MediaNameValidationMessage);

        vm.MediaName = "Office Backup";
        vm.ValidateField(AddToListDialogViewModel.ValidationTarget.MediaName);
        Assert.Null(vm.MediaNameValidationMessage);
    }

    [Fact]
    public void NewMediaTarget_ShowsTheNameErrorUnderTheMediaName()
    {
        var vm = new AddToListDialogViewModel
        {
            SourceMode = AddToListSourceMode.Folder,
            SourceValue = "C:\\Music",
            TargetPlacement = AddToListTargetPlacement.NewMedia,
            MediaName = ""
        };

        vm.ValidateField(AddToListDialogViewModel.ValidationTarget.MediaName);
        Assert.Equal("Enter a media name.", vm.MediaNameValidationMessage);
        Assert.Null(vm.FolderPathValidationMessage);
    }

    [Fact]
    public void NewMediaTarget_RequiresMediaNameForFolderFlow()
    {
        var vm = new AddToListDialogViewModel
        {
            SourceMode = AddToListSourceMode.Folder,
            SourceValue = "C:\\Music",
            TargetPlacement = AddToListTargetPlacement.NewMedia,
            MediaName = ""
        };

        Assert.False(vm.CanConfirm);
        Assert.Equal("Enter a media name.", vm.ValidationMessage);
    }

    [Fact]
    public void TitleOnlySource_RequiresOnlyAMediaName()
    {
        var provider = new FakeDriveProvider([]);
        var vm = new AddToListDialogViewModel(provider, AddToListSourceMode.TitleOnly);

        Assert.True(vm.IsSourceTitleOnly);
        Assert.False(vm.CanConfirm);
        Assert.Equal("A media name is required.", vm.ValidationMessage);

        vm.MediaName = "   ";
        Assert.False(vm.CanConfirm);

        vm.MediaName = "Office Backup";
        Assert.True(vm.CanConfirm);
        Assert.Null(vm.SelectedDrive);
        vm.ConfirmCommand.Execute(null);
        Assert.True(vm.DialogAccepted);
    }

    [Fact]
    public void TitleOnlySource_CancelLeavesDialogUnaccepted()
    {
        var vm = new AddToListDialogViewModel(new FakeDriveProvider([]))
        {
            SourceMode = AddToListSourceMode.TitleOnly,
            MediaName = "Unsaved Disc"
        };

        Assert.True(vm.CanConfirm);
        Assert.False(vm.DialogAccepted);
    }

    [Fact]
    public void ValidFolderFlow_CanConfirmAndAccept()
    {
        var vm = new AddToListDialogViewModel
        {
            SourceMode = AddToListSourceMode.Folder,
            SourceValue = "C:\\Music",
            MediaName = "My Media",
            TargetPlacement = AddToListTargetPlacement.NewMedia
        };

        Assert.True(vm.CanConfirm);
        vm.ConfirmCommand.Execute(null);
        Assert.True(vm.DialogAccepted);
    }

    [Fact]
    public void SetTargetParent_CapturesDestinationAtOpenTime()
    {
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider([]));

        vm.SetTargetParent("folder-1", "Concerts");

        // The captured id is what the caller applies after confirmation; it does not read tree
        // selection again, so the parent cannot drift while the dialog is open (#1060).
        Assert.Equal("folder-1", vm.TargetParentId);
        Assert.True(vm.HasTargetParentDescription);
        Assert.Contains("Concerts", vm.TargetParentDescription, StringComparison.Ordinal);
    }

    [Fact]
    public void SetTargetParent_WithoutName_HidesDestinationDescription()
    {
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider([]));

        vm.SetTargetParent(null, null);

        Assert.Equal(DropDestination.LibraryRootId, vm.TargetParentId);
        Assert.False(vm.HasTargetParentDescription);
    }

    [Fact]
    public void TargetParentDescription_HidesWhenAddingAsNewMedia()
    {
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider([]));
        vm.SetTargetParent("folder-1", "Concerts");
        Assert.True(vm.HasTargetParentDescription);

        vm.TargetPlacement = AddToListTargetPlacement.NewMedia;

        Assert.False(vm.HasTargetParentDescription);
    }
}
