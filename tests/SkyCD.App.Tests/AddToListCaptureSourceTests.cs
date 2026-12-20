using System;
using Avalonia.Controls;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Catalog;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Sources;
using Xunit;
using SkyCD.SDK.Models;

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

    private sealed class SetupProvider : ILiveSource
    {
        public int Disposals { get; private set; }
        public bool Invalid { get; set; }
        public bool OmitPage { get; init; }
        public (string FolderType, string? CatalogPath, string? ParentId)? Context { get; private set; }
        public System.Type ConfigurationModelType => typeof(TestConfiguration);
        public sealed class TestConfiguration : ILiveSourceConfigurationModel
        {
            public bool IsEnabled { get; init; } = true;
            public string? AccountId { get; init; }
        }
        public LiveSourceType Type => LiveSourceType.SourceFactory;
        public IReadOnlyCollection<string> SupportedFolderTypes { get; } = ["file", "camera", "mjpeg"];
        public Task RegisterAsync(CatalogItem folder, ICatalogMediaToken token, CancellationToken cancellationToken) =>
            Task.CompletedTask;
        public Task UnregisterAsync(ICatalogMediaToken token, CancellationToken cancellationToken) => Task.CompletedTask;
        public TaskCompletionSource<ILiveSourceConfigurationArea>? Pending { get; set; }
        public CancellationToken SetupToken { get; private set; }

        public ILiveSourceConfigurationArea CreatePage() => new SkyCD.TestSupport.TestLiveSourceArea(() => new Control(),
            new TestConfiguration { AccountId = OmitPage ? null : "account-1" }, _ => Task.FromResult(!Invalid), () => Disposals++);

        public async Task<ILiveSourceConfigurationArea> CreateConfigurationAreaAsync(string folderType, string? catalogPath, string? catalogParentId, ILiveSourceConfigurationModel? initialConfiguration,
            CancellationToken cancellationToken = default)
        {
            Context = (folderType, catalogPath, catalogParentId);
            SetupToken = cancellationToken;
            return Pending is { } pending ? await pending.Task : CreatePage();
        }
    }

    [Fact]
    public async Task CaptureSetupUsesTheSelectedTypeAndPreservesAcceptedSettingsAfterClose()
    {
        var source = new SetupProvider();
        using var vm = CreateViewModel(new AddToListCaptureSource("test", "Camera", source, "camera"));
        vm.CatalogPath = "/catalog.skycd";
        vm.SetTargetParent("parent", "Selected folder");
        vm.SourceMode = AddToListSourceMode.CaptureSource;
        vm.CaptureDestination = Destination;

        await vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(vm.DialogAccepted);
        Assert.Equal(("camera", "/catalog.skycd", "parent"), source.Context);
        vm.Dispose();
        Assert.Equal("account-1", Assert.IsType<SetupProvider.TestConfiguration>(vm.CaptureSettings).AccountId);
        Assert.Equal(1, source.Disposals);
    }

    [Fact]
    public async Task ChangingTypeCancelsAndDisposesThePreviousPage()
    {
        var first = new SetupProvider();
        var second = new SetupProvider();
        using var vm = CreateViewModel(new AddToListCaptureSource("test", "Camera", first, "camera"), new("test", "File", second, "file"));
        vm.SourceMode = AddToListSourceMode.CaptureSource;
        await vm.LoadCaptureSetupAsync();

        vm.RestoreCaptureSource("test", "file");
        await vm.LoadCaptureSetupAsync();

        Assert.Equal(("file", null, null), second.Context);
        Assert.True(first.SetupToken.IsCancellationRequested);
        Assert.Equal(1, first.Disposals);
        Assert.NotNull(vm.CaptureSetupContent);
        vm.Dispose();
        Assert.Equal(1, second.Disposals);
    }

    [Fact]
    public async Task APageThatFinishesAfterSwitchingIsDisposed()
    {
        var first = new SetupProvider { Pending = new TaskCompletionSource<ILiveSourceConfigurationArea>() };
        var second = new SetupProvider { OmitPage = true };
        using var vm = CreateViewModel(new AddToListCaptureSource("first", "Camera", first, "camera"), new("second", "File", second, "file"));
        vm.SourceMode = AddToListSourceMode.CaptureSource;
        var loading = vm.LoadCaptureSetupAsync();
        vm.RestoreCaptureSource("second", "file");
        first.Pending.SetResult(first.CreatePage());
        await loading;

        Assert.Equal(1, first.Disposals);
        Assert.NotNull(vm.CaptureSetupContent);
        vm.CaptureDestination = Destination;
        await vm.ConfirmCommand.ExecuteAsync(null);
        Assert.True(vm.DialogAccepted);
        Assert.Null(Assert.IsType<SetupProvider.TestConfiguration>(vm.CaptureSettings).AccountId);
    }

    [Fact]
    public async Task InvalidPluginSettingsLeaveTheDialogOpen()
    {
        var source = new SetupProvider { Invalid = true };
        using var vm = CreateViewModel(new AddToListCaptureSource("test", "Camera", source, "camera"));
        vm.SourceMode = AddToListSourceMode.CaptureSource;
        vm.CaptureDestination = Destination;
        await vm.ConfirmCommand.ExecuteAsync(null);

        Assert.False(vm.DialogAccepted);
        Assert.Null(vm.CaptureMessage);
        Assert.Null(vm.CaptureSettings);
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative")]
    public void CaptureRequiresAnAbsoluteDestination(string destination)
    {
        using var vm = CreateViewModel(new AddToListCaptureSource("test", "Camera", new SetupProvider(), "camera"));
        vm.SourceMode = AddToListSourceMode.CaptureSource;
        vm.CaptureDestination = destination;

        Assert.False(vm.CanConfirm);
        vm.SelectCaptureDestination(Destination, "Driveway");
        Assert.True(vm.CanConfirm);
        Assert.Equal("Driveway", vm.CaptureLabel);

        vm.CaptureLabel = "Front door";
        vm.SelectCaptureDestination(Destination, "Back door");
        Assert.Equal("Front door", vm.CaptureLabel);
    }

    [Fact]
    public void SelectSourceRejectsCaptureWithoutProviders()
    {
        using var vm = CreateViewModel();
        vm.SelectSourceCommand.Execute("CaptureSource");

        Assert.False(vm.HasCaptureProviders);
        Assert.NotEqual(AddToListSourceMode.CaptureSource, vm.SourceMode);
    }

    private static string Destination => Path.GetFullPath(Path.Combine(Path.GetTempPath(), "skycd-captures"));

    private static AddToListDialogViewModel CreateViewModel(params AddToListCaptureSource[] options) =>
        new(new FakeDriveProvider(), liveCaptureSources: options);
}
