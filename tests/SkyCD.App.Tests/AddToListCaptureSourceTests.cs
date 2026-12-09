using System;
using Avalonia.Controls;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Catalog;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.App.Tests;

public class AddToListCaptureSourceTests
{
    private sealed class FakeDriveProvider : IMediaDriveProvider
    {
        public event EventHandler? DrivesChanged
        {
            add { }
            remove { }
        }

        public IReadOnlyList<MediaDriveInfo> GetSupportedDrives() => [];
        public MediaDriveInfo? GetDrive(string drivePathOrName) => null;
    }

    private class FakeCaptureProvider(IReadOnlyList<SourceDevice>? devices = null, string providerId = "fake-capture")
        : ISourceFactoryPluginCapability
    {
        public SourceDraft? LastDraft { get; private set; }

        public string ProviderId => providerId;

        public string DisplayName => "Fake capture";

        public IReadOnlyList<SourceKind> GetSourceKinds() =>
        [
            new("file", "File", "Capture file", UseFilePicker: true),
            new("camera", "Local device", "Capture device", UseDevicePicker: true),
            new("mjpeg", "MJPEG URL", "MJPEG stream URL")
        ];

        public IReadOnlyList<SourceDevice> GetDevices(string kindId) => devices ?? [];

        public Task<SourceProbeResult> ProbeAsync(SourceConfiguration configuration,
            CancellationToken cancellationToken = default) => Task.FromResult(SourceProbeResult.Available());

        public Task<SourcePreviewResult> CapturePreviewAsync(SourceConfiguration configuration,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(SourcePreviewResult.Failed("Camera is busy."));

        public IReadOnlyList<SourceConfiguration> GetSources() => [];

        public Task<SourceConfiguration> AddSourceAsync(SourceDraft draft,
            CancellationToken cancellationToken = default)
        {
            LastDraft = draft;
            return Task.FromResult(new SourceConfiguration("source-1", draft.KindId, draft.Location,
                draft.DestinationFolder, draft.CatalogFolder, draft.Label));
        }

        public Task RemoveSourceAsync(string sourceId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public IReadOnlyList<SourceDetectorDescriptor> GetDetectors() => [];

        public SourceDetectorSettings GetDetectorSettings() =>
            new(null, new Dictionary<string, double>());

        public Task SaveDetectorSettingsAsync(SourceDetectorSettings settings,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public event EventHandler? SourcesChanged
        {
            add { }
            remove { }
        }
    }

    private sealed class SetupProvider : FakeCaptureProvider, ILiveSource
    {
        public int Disposals { get; private set; }
        public bool Invalid { get; set; }
        public bool OmitPage { get; init; }
        public (string FolderType, string? CatalogPath, string? ParentId)? Context { get; private set; }
        public LiveSourceType Type => LiveSourceType.SourceFactory;
        public IReadOnlyCollection<string> SupportedFolderTypes { get; } = ["file", "camera", "mjpeg"];
        public Task RegisterAsync(CatalogRecord folder, ICatalogMediaToken token, CancellationToken cancellationToken) =>
            Task.CompletedTask;
        public Task UnregisterAsync(ICatalogMediaToken token, CancellationToken cancellationToken) => Task.CompletedTask;
        public TaskCompletionSource<PluginConfigurationPage>? Pending { get; set; }
        public CancellationToken SetupToken { get; private set; }

        public PluginConfigurationPage CreatePage() => new(() => new Control(), _ =>
            Task.FromResult(new PluginConfigurationResult
            {
                Success = !Invalid,
                Error = Invalid ? "Invalid test draft" : null,
                Settings = new Dictionary<string, string?> { ["account_id"] = "account-1" }
            }), () => Disposals++);

        public async Task<PluginConfigurationPage?> GetFormFieldsForCreateAsync(string folderType, string? catalogPath, string? catalogParentId,
            CancellationToken cancellationToken = default)
        {
            Context = (folderType, catalogPath, catalogParentId);
            SetupToken = cancellationToken;
            if (OmitPage)
                return null;

            return Pending is { } pending ? await pending.Task : CreatePage();
        }
    }

    [Fact]
    public async Task LiveCaptureOptionCanConfigureAFolderWithoutALegacyProvider()
    {
        var source = new SetupProvider();
        var option = new AddToListCaptureSource("test", "Camera", LiveSource: source, FolderType: "camera");
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider(), liveCaptureSources: [option])
        {
            CatalogPath = "/catalog.skycd"
        };
        vm.SetTargetParent("parent", "Selected folder");
        vm.SelectSourceCommand.Execute(nameof(AddToListSourceMode.CaptureSource));
        vm.CaptureDestination = Destination;
        await vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(vm.DialogAccepted);
        Assert.Null(vm.SelectedCaptureProvider);
        Assert.Same(source, vm.CaptureLiveSource);
        Assert.Equal(("camera", "/catalog.skycd", "parent"), source.Context);
        Assert.Equal("account-1", vm.CreateCaptureDraft().Settings["account_id"]);
    }

    [Fact]
    public async Task SetupProvider_SwitchAndCloseDisposePages()
    {
        var first = new SetupProvider();
        var second = new SetupProvider();
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider(), captureProviders: [first, second]);
        vm.SourceMode = AddToListSourceMode.CaptureSource;
        await vm.LoadCaptureSetupAsync();
        Assert.NotNull(vm.CaptureSetupContent);
        vm.SelectedCaptureProvider = second;
        await vm.LoadCaptureSetupAsync();
        Assert.Equal(1, first.Disposals);
        Assert.True(first.SetupToken.IsCancellationRequested);
        vm.Dispose();
        Assert.Equal(1, second.Disposals);
        Assert.Null(vm.CaptureSetupContent);
    }

    [Fact]
    public async Task SetupProvider_LateCreationIsDisposedAfterSwitch()
    {
        var provider = new SetupProvider { Pending = new TaskCompletionSource<PluginConfigurationPage>() };
        var legacy = new FakeCaptureProvider();
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider(), captureProviders: [provider, legacy]);
        vm.SourceMode = AddToListSourceMode.CaptureSource;
        var loading = vm.LoadCaptureSetupAsync();
        vm.SelectedCaptureProvider = legacy;
        provider.Pending.SetResult(provider.CreatePage());
        await loading;
        Assert.Equal(1, provider.Disposals);
        Assert.Null(vm.CaptureSetupContent);
        Assert.True(vm.ShowLegacyCaptureFields);
    }

    [Fact]
    public async Task SetupProvider_ChangingFolderTypeReloadsPage()
    {
        var provider = new SetupProvider();
        using var vm = CreateViewModel(provider);
        vm.SetTargetParent(null, "Library");
        vm.SourceMode = AddToListSourceMode.CaptureSource;
        await vm.LoadCaptureSetupAsync();
        var originalToken = provider.SetupToken;

        vm.SelectedCaptureKind = vm.CaptureKinds.First(kind => kind.Id == "camera");
        await vm.LoadCaptureSetupAsync();

        Assert.Equal(("camera", null, null), provider.Context);
        Assert.True(originalToken.IsCancellationRequested);
        Assert.Equal(1, provider.Disposals);
        Assert.NotNull(vm.CaptureSetupContent);
    }

    [Fact]
    public async Task SetupProvider_NullPageUsesBuiltInCaptureFields()
    {
        var provider = new SetupProvider { OmitPage = true };
        using var vm = CreateUrlViewModel(provider);
        await vm.LoadCaptureSetupAsync();

        Assert.True(vm.ShowCaptureLocationField);
        await vm.ConfirmCommand.ExecuteAsync(null);
        Assert.True(vm.DialogAccepted);

        vm.Dispose();
        await vm.AddCaptureSourceAsync();
        Assert.Equal("http://example.com/stream.mjpg", provider.LastDraft!.Location);
    }

    [Fact]
    public async Task SetupProvider_InvalidDraftStaysOpenAndDoesNotAddSource()
    {
        var provider = new SetupProvider { Invalid = true };
        using var vm = CreateViewModel(provider);
        vm.SourceMode = AddToListSourceMode.CaptureSource;
        vm.CaptureLabel = "Purchases";
        vm.CaptureDestination = Destination;
        await vm.ConfirmCommand.ExecuteAsync(null);
        Assert.False(vm.DialogAccepted);
        Assert.Equal("Invalid test draft", vm.CaptureMessage);
        await Assert.ThrowsAsync<OperationCanceledException>(() => vm.AddCaptureSourceAsync());
        Assert.Null(provider.LastDraft);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Purchases")]
    public async Task SetupProvider_AcceptedSettingsAndContextSurviveDialogClose(string label)
    {
        var provider = new SetupProvider();
        using var vm = CreateViewModel(provider);
        vm.CatalogPath = "/catalog.skycd";
        vm.SetTargetParent("parent-1", "Purchases");
        vm.SourceMode = AddToListSourceMode.CaptureSource;
        vm.CaptureLabel = label;
        vm.CaptureDestination = Destination;
        await vm.ConfirmCommand.ExecuteAsync(null);
        Assert.True(vm.DialogAccepted);
        Assert.Equal(("file", "/catalog.skycd", "parent-1"), provider.Context);
        Assert.False(vm.ShowLegacyCaptureFields);
        Assert.False(vm.ShowCaptureFilePicker);
        Assert.Null(await vm.CapturePreviewAsync());
        vm.Dispose();
        await vm.AddCaptureSourceAsync();
        Assert.Equal("account-1", provider.LastDraft!.Settings["account_id"]);
        Assert.Equal(provider.ProviderId, provider.LastDraft.Location);
        Assert.Equal(label, provider.LastDraft.Label);
        Assert.Equal(Destination, provider.LastDraft.DestinationFolder);
    }

    private static string Destination => Path.GetFullPath(Path.Combine(Path.GetTempPath(), "skycd-captures"));

    private static AddToListDialogViewModel CreateViewModel(FakeCaptureProvider provider) =>
        new(new FakeDriveProvider(), captureProviders: [provider]);

    private static AddToListDialogViewModel CreateUrlViewModel(FakeCaptureProvider provider,
        string location = "http://example.com/stream.mjpg", string? destination = null)
    {
        var vm = CreateViewModel(provider);
        vm.SourceMode = AddToListSourceMode.CaptureSource;
        vm.SelectedCaptureKind = vm.CaptureKinds.First(kind => kind.Id == "mjpeg");
        vm.CaptureDestination = destination ?? Destination;
        vm.CaptureLocation = location;
        vm.CaptureLabel = "Front door";
        return vm;
    }

    [Fact]
    public void RestoreCaptureSource_PreselectsProviderAndSourceType()
    {
        var rememberedProvider = new FakeCaptureProvider(providerId: "remembered");
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider(),
            captureProviders: [new FakeCaptureProvider(), rememberedProvider]);

        vm.RestoreCaptureSource(rememberedProvider.ProviderId, "mjpeg");
        vm.RestoreSourcePage("CaptureSource");

        Assert.True(vm.IsSourceCapture);
        Assert.Same(rememberedProvider, vm.SelectedCaptureProvider);
        Assert.Equal("mjpeg", vm.SelectedCaptureKind?.Id);
    }

    [Fact]
    public void CaptureSource_RequiresPhysicalDestination()
    {
        using var vm = CreateUrlViewModel(new FakeCaptureProvider(), destination: "  ");

        Assert.False(vm.CanConfirm);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.CaptureDestinationIsRequired), vm.ValidationMessage);
    }

    [Fact]
    public void CaptureSource_RejectsRelativeDestination()
    {
        using var vm = CreateUrlViewModel(new FakeCaptureProvider(), destination: "captures");

        Assert.False(vm.CanConfirm);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.CaptureDestinationNotAbsolute), vm.ValidationMessage);
        vm.ValidateField(AddToListDialogViewModel.ValidationTarget.CaptureDestination);
        Assert.Equal(vm.ValidationMessage, vm.CaptureDestinationValidationMessage);
        Assert.Null(vm.CaptureLocationValidationMessage);
    }

    [Fact]
    public void CaptureSource_RequiresLocation()
    {
        using var vm = CreateUrlViewModel(new FakeCaptureProvider(), location: "  ");

        Assert.False(vm.CanConfirm);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.CaptureSourceLocationRequired), vm.ValidationMessage);
        vm.ValidateField(AddToListDialogViewModel.ValidationTarget.CaptureLocation);
        Assert.Equal(vm.ValidationMessage, vm.CaptureLocationValidationMessage);
        Assert.Null(vm.CaptureDestinationValidationMessage);
    }

    [Fact]
    public void UrlKind_RejectsAnInvalidUrl()
    {
        using var vm = CreateUrlViewModel(new FakeCaptureProvider(), location: "not a stream");

        Assert.False(vm.CanConfirm);
        Assert.Equal(LocalizationService.Current.Get(TextKeys.CaptureSourceUrlInvalid), vm.ValidationMessage);
        vm.ValidateField(AddToListDialogViewModel.ValidationTarget.CaptureLocation);
        Assert.Equal(vm.ValidationMessage, vm.CaptureLocationValidationMessage);
    }

    [Fact]
    public void UrlKind_AcceptsAnAbsoluteUrl()
    {
        using var vm = CreateUrlViewModel(new FakeCaptureProvider());

        Assert.Null(vm.ValidationMessage);
        Assert.True(vm.CanConfirm);
    }

    [Fact]
    public void DeviceKind_FillsThePickerAndDefaultsTheSelection()
    {
        var provider = new FakeCaptureProvider([new SourceDevice("cam-0", "Integrated camera")]);
        using var vm = CreateViewModel(provider);
        vm.SourceMode = AddToListSourceMode.CaptureSource;

        vm.SelectedCaptureKind = vm.CaptureKinds.First(kind => kind.Id == "camera");

        Assert.True(vm.ShowCaptureDevicePicker);
        Assert.False(vm.ShowCaptureLocationField);
        Assert.Single(vm.CaptureDevices);
        Assert.Equal("cam-0", vm.SelectedCaptureDevice?.Id);
        Assert.Equal("cam-0", vm.ResolveCaptureLocation());
    }

    [Fact]
    public void DeviceKind_WithoutDevices_ShowsAnInlineMessage()
    {
        using var vm = CreateViewModel(new FakeCaptureProvider());

        vm.SourceMode = AddToListSourceMode.CaptureSource;
        vm.SelectedCaptureKind = vm.CaptureKinds.First(kind => kind.Id == "camera");

        Assert.Empty(vm.CaptureDevices);
        Assert.Equal(LocalizationService.Current.Get(UiKeys.CaptureNoDevices), vm.CaptureMessage);
    }

    [Fact]
    public void FileKind_UsesTheTrimmedPathAsLocation()
    {
        using var vm = CreateViewModel(new FakeCaptureProvider());
        vm.SourceMode = AddToListSourceMode.CaptureSource;
        vm.SelectedCaptureKind = vm.CaptureKinds.First(kind => kind.Id == "file");

        vm.CaptureLocation = "  C:\\frames\\0001.jpg  ";

        Assert.True(vm.ShowCaptureFilePicker);
        Assert.Equal("C:\\frames\\0001.jpg", vm.ResolveCaptureLocation());
    }

    [Fact]
    public void CreateCaptureDraft_UsesTheRequiredNameAsTheCatalogFolder()
    {
        using var vm = CreateUrlViewModel(new FakeCaptureProvider());

        var draft = vm.CreateCaptureDraft();

        Assert.Equal("mjpeg", draft.KindId);
        Assert.Equal("http://example.com/stream.mjpg", draft.Location);
        Assert.Equal(Destination, draft.DestinationFolder);
        Assert.Equal("Front door", draft.CatalogFolder);
        Assert.Equal("Front door", draft.Label);
    }

    [Fact]
    public void CaptureSource_RequiresAName()
    {
        using var vm = CreateUrlViewModel(new FakeCaptureProvider());

        vm.CaptureLabel = "  ";

        Assert.False(vm.CanConfirm);
        vm.ValidateField(AddToListDialogViewModel.ValidationTarget.CaptureName);
        Assert.Equal(LocalizationService.Current.Get(UiKeys.CaptureNameRequired), vm.CaptureNameValidationMessage);
    }

    [Fact]
    public void SelectCaptureDestination_FillsBlankNameAndPreservesExistingName()
    {
        using var vm = CreateUrlViewModel(new FakeCaptureProvider());
        vm.CaptureLabel = "  ";

        vm.SelectCaptureDestination(Destination, "Driveway");

        Assert.Equal(Destination, vm.CaptureDestination);
        Assert.Equal("Driveway", vm.CaptureLabel);
        Assert.True(vm.CanConfirm);

        vm.CaptureLabel = "Front door";
        vm.SelectCaptureDestination(Destination, "Back door");
        Assert.Equal("Front door", vm.CaptureLabel);
    }

    [Fact]
    public async Task AddCaptureSourceAsync_DelegatesTheDraftToTheProvider()
    {
        var provider = new FakeCaptureProvider();
        using var vm = CreateUrlViewModel(provider);
        vm.CaptureLabel = "Front door";

        var configuration = await vm.AddCaptureSourceAsync();

        Assert.Equal("source-1", configuration.SourceId);
        Assert.NotNull(provider.LastDraft);
        Assert.Equal("Front door", provider.LastDraft!.Label);
        Assert.Equal(Destination, provider.LastDraft.DestinationFolder);
    }

    [Fact]
    public async Task LegacyProvider_ConfirmAndAddAfterClosePreserveLocation()
    {
        var provider = new FakeCaptureProvider();
        using var vm = CreateUrlViewModel(provider);
        await vm.ConfirmCommand.ExecuteAsync(null);
        Assert.True(vm.DialogAccepted);
        Assert.True(vm.ShowLegacyCaptureFields);
        vm.Dispose();
        await vm.AddCaptureSourceAsync();
        Assert.Equal("http://example.com/stream.mjpg", provider.LastDraft!.Location);
        Assert.Empty(provider.LastDraft.Settings);
    }

    [Fact]
    public async Task CapturePreviewAsync_ReportsFailuresInline()
    {
        using var vm = CreateUrlViewModel(new FakeCaptureProvider());

        var result = await vm.CapturePreviewAsync();

        Assert.False(result?.Succeeded ?? true);
        Assert.Equal("Camera is busy.", vm.CaptureMessage);
        Assert.False(vm.IsCapturePreviewRunning);
    }

    [Fact]
    public void SelectSource_RejectsCaptureWithoutProviders()
    {
        using var vm = new AddToListDialogViewModel(new FakeDriveProvider());

        vm.SelectSourceCommand.Execute("CaptureSource");

        Assert.False(vm.HasCaptureProviders);
        Assert.NotEqual(AddToListSourceMode.CaptureSource, vm.SourceMode);
    }

    [Fact]
    public void CaptureMode_HidesTheNameAndDestinationRows()
    {
        using var vm = CreateUrlViewModel(new FakeCaptureProvider());

        Assert.True(vm.IsSourceCapture);
        Assert.False(vm.IsNameEntryVisible);
        Assert.False(vm.IsDestinationSectionVisible);
    }
}
