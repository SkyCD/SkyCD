using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Sources;
using Xunit;
using SkyCD.SDK.Models;

namespace SkyCD.App.Tests;

public sealed class AddToListLiveInternetSourceTests
{
    [Fact]
    public async Task SelectionLoadsSetupAndConfirmationKeepsAcceptedSettingsAfterClose()
    {
        var source = new SetupSource();
        var option = new AddToListInternetSource("Library feed", LiveSource: source, FolderType: "test.feed");
        using var vm = new AddToListDialogViewModel(deferDriveEnumeration: true, liveInternetSources: [option])
        {
            CatalogPath = "/test/catalog.skycd",
        };
        vm.SetTargetParent("parent", "Parent");

        vm.SelectSourceCommand.Execute(nameof(AddToListSourceMode.Internet));
        Assert.Same(option, vm.SelectedInternetSource);
        Assert.True(vm.IsSourceInternet);
        Assert.Equal(("test.feed", "/test/catalog.skycd", "parent"), source.Request);
        Assert.Same(source.Content, vm.LiveInternetSetupContent);

        vm.MediaName = "Purchases";
        await vm.ConfirmCommand.ExecuteAsync(null);
        Assert.True(vm.DialogAccepted);

        vm.Dispose();
        Assert.Equal(1, source.Disposals);
        Assert.Equal("selected", vm.AcceptedLiveInternetSettings["account"]);
    }

    [Fact]
    public async Task RejectedSettingsKeepDialogOpenAndChangingSourceDisposesSetup()
    {
        var source = new SetupSource { Reject = true };
        var option = new AddToListInternetSource("Library feed", LiveSource: source, FolderType: "test.feed");
        using var vm = new AddToListDialogViewModel(deferDriveEnumeration: true, liveInternetSources: [option]);
        vm.SelectedInternetSource = option;
        vm.MediaName = "Purchases";

        await vm.ConfirmCommand.ExecuteAsync(null);
        Assert.False(vm.DialogAccepted);
        Assert.Empty(vm.AcceptedLiveInternetSettings);
        Assert.Equal("Select an account.", vm.LiveInternetSetupMessage);

        vm.SelectSourceCommand.Execute(nameof(AddToListSourceMode.TitleOnly));
        Assert.Null(vm.LiveInternetSetupContent);
        Assert.Equal(1, source.Disposals);
    }

    [Theory]
    [InlineData("smb://files.test/share", "smb")]
    [InlineData("https://files.test/documents", "webdavs")]
    public void DroppedAddressSelectsTheInstalledLiveSource(string address, string folderType)
    {
        var setup = new SetupSource();
        var option = new AddToListInternetSource("Network source", LiveSource: setup, FolderType: folderType);
        using var vm = new AddToListDialogViewModel(deferDriveEnumeration: true, liveInternetSources: [option])
        {
            CatalogPath = "/test/catalog.skycd",
        };
        var accepted = DropSourceResolver.Resolve([], address, [], new HashSet<string> { folderType });

        vm.ApplyDroppedSources(accepted);

        Assert.Single(accepted);
        Assert.Same(option, vm.SelectedInternetSource);
        Assert.Equal("files.test", vm.MediaName);
        Assert.Equal(folderType, setup.Request?.Type);
        Assert.Empty(DropSourceResolver.Resolve([], address, [], new HashSet<string>()));
    }

    [Fact]
    public void RestoredFolderTypeSelectsTheSameLiveSource()
    {
        var option = new AddToListInternetSource("Selected source", LiveSource: new SetupSource(), FolderType: "webdavs");
        using var vm = new AddToListDialogViewModel(deferDriveEnumeration: true,
            liveInternetSources: [new("Other source", LiveSource: new SetupSource(), FolderType: "smb"), option]);

        vm.RestoreInternetProtocol("webdavs");
        vm.RestoreSourcePage(nameof(AddToListSourceMode.Internet));

        Assert.Same(option, vm.SelectedInternetSource);
    }

    private sealed class SetupSource : ILiveSource
    {
        public System.Type ConfigurationModelType => typeof(TestConfiguration);
        private sealed class TestConfiguration : ILiveSourceConfigurationModel
        {
            public bool IsEnabled { get; init; } = true;
        }
        public LiveSourceType Type => LiveSourceType.InternetSource;
        public IReadOnlyCollection<string> SupportedFolderTypes { get; } = ["test.feed"];
        public (string Type, string? CatalogPath, string? ParentId)? Request { get; private set; }
        public Control Content { get; } = new TextBox();
        public bool Reject { get; init; }
        public int Disposals { get; private set; }

        public Task<PluginConfigurationPage?> GetFormFieldsForCreateAsync(string folderType, string? catalogPath,
            string? catalogParentId, CancellationToken cancellationToken = default)
        {
            Request = (folderType, catalogPath, catalogParentId);
            return Task.FromResult<PluginConfigurationPage?>(new(() => Content, _ => Task.FromResult(new PluginConfigurationResult
            {
                Success = !Reject,
                Error = Reject ? "Select an account." : null,
                Settings = new Dictionary<string, string?> { ["account"] = "selected" },
            }), () => Disposals++));
        }

        public Task RegisterAsync(CatalogItem folder, ICatalogMediaToken token, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task UnregisterAsync(ICatalogMediaToken token, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
