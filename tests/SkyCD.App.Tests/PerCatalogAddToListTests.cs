using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Accounts;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Accounts;
using SkyCD.UI.Localization;
using Xunit;
using Avalonia.Media;

namespace SkyCD.App.Tests;

public class PerCatalogAddToListTests
{
    [Fact]
    public async Task MagixRequiresSignInForEachAddDialogEvenForALinkedFolder()
    {
        var session = new FakeAccountSession(ConnectedStatus() with { ProviderId = "magix", DisplayName = "MAGIX" });
        using var vm = new AddToListDialogViewModel(accountSessions: [session]);
        vm.SetAccountFolderDescriptors([new CatalogAccountDescriptor
        {
            FolderId = "magix-source",
            FolderName = "My software",
            ProviderId = "magix",
            AccountKey = "default",
            HasFolderConnection = true
        }]);
        vm.SetTargetParent("other-folder", "Other folder");
        await vm.RefreshAccountsAsync();
        vm.SelectedInternetSource = Assert.Single(vm.InternetSources, source => source.DisplayName == "MAGIX");

        var connector = Assert.Single(vm.VisibleAccountConnectors);
        Assert.True(vm.IsNameEntryVisible);
        Assert.True(vm.IsDestinationSectionVisible);
        vm.SelectTargetCommand.Execute("NewMedia");
        Assert.True(vm.IsTargetNewMedia);
        vm.SelectTargetCommand.Execute("SelectedFolder");
        Assert.False(connector.ShowSignOut);
        Assert.True(connector.ShowConnect);
        Assert.True(connector.ConnectCommand.CanExecute(null));
        Assert.False(vm.CanConfirm);
        Assert.False(connector.ShowStatusDetails);
        Assert.False(vm.ConfirmCommand.CanExecute(null));

        vm.SetTargetParent("magix-source", "My software", canAdd: false);
        Assert.False(connector.ShowSignOut);
        Assert.True(connector.ShowConnect);
        Assert.False(vm.CanConfirm);
        Assert.False(vm.CanTargetSelectedFolder);
        Assert.True(vm.IsTargetNewMedia);
        vm.SelectTargetCommand.Execute("SelectedFolder");
        Assert.True(vm.IsTargetNewMedia);

        await connector.ConnectCommand.ExecuteAsync(null);
        Assert.False(connector.ShowConnect);
        Assert.True(connector.ShowSignOut);
        Assert.True(vm.CanConfirm);
        Assert.True(vm.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public async Task InternetSourcePickerSupportsAccountOnlyAndEmptyRegistries()
    {
        var registry = RemoteCatalogProviderRegistry.ForEnabledProviders([]);
        using var noSources = new AddToListDialogViewModel(internetProviders: registry);
        noSources.SelectSourceCommand.Execute("Internet");
        Assert.False(noSources.HasInternetSources);
        Assert.False(noSources.IsInternetSourceSection);
        Assert.Empty(noSources.InternetSourceGroups);

        var session = new FakeAccountSession(ConnectedStatus());
        using var accountOnly = new AddToListDialogViewModel(
            accountSessions: [session], internetProviders: registry);
        await accountOnly.RefreshAccountsAsync();
        Assert.Equal(1, session.StatusReads);
        accountOnly.SelectSourceCommand.Execute("Internet");
        Assert.True(accountOnly.IsSourceFromAccount);
        Assert.Equal("JetBrains", accountOnly.SelectedInternetSource?.DisplayName);
        Assert.Equal(UiKeys.InternetSourceSoftwareShops, Assert.Single(accountOnly.InternetSourceGroups).Key);
        Assert.True(accountOnly.CanConfirm);
    }

    [Fact]
    public async Task InternetSourcePickerGroupsAvailableSourcesInDisplayOrder()
    {
        using var vm = new AddToListDialogViewModel(accountSessions:
        [
            new FakeAccountSession(ConnectedStatus() with { ProviderId = "steam", DisplayName = "Steam" }),
            new FakeAccountSession(ConnectedStatus() with { ProviderId = "microsoft365", DisplayName = "Microsoft 365" }),
            new FakeAccountSession(ConnectedStatus()),
            new FakeAccountSession(ConnectedStatus() with { ProviderId = "custom", DisplayName = "Custom" })
        ]);
        await vm.RefreshAccountsAsync();

        Assert.Collection(vm.InternetSourceGroups,
            group =>
            {
                Assert.Equal(UiKeys.InternetSourceNetworkProtocols, group.Key);
                Assert.Equal(vm.InternetProtocols, group.Select(source => source.Protocol));
            },
            group =>
            {
                Assert.Equal(UiKeys.InternetSourceSoftwareShops, group.Key);
                Assert.Equal(new[] { "JetBrains", "Microsoft 365" }, group.Select(source => source.DisplayName));
            },
            group =>
            {
                Assert.Equal(UiKeys.InternetSourceGameShops, group.Key);
                Assert.Equal("Steam", Assert.Single(group).DisplayName);
            },
            group =>
            {
                Assert.Equal(UiKeys.InternetSourceOtherAccounts, group.Key);
                Assert.Equal("Custom", Assert.Single(group).DisplayName);
            });
    }

    [Fact]
    public async Task InternetSourcePickerUsesAnIconPerAccountType()
    {
        var firstIcon = new DrawingImage();
        var secondIcon = new DrawingImage();
        var first = new FakeAccountSession(ConnectedStatus() with { ProviderId = "first", DisplayName = "First type" }) { Icon = firstIcon };
        var second = new FakeAccountSession(ConnectedStatus() with { ProviderId = "second", DisplayName = "Second type" }) { Icon = secondIcon };
        using var vm = new AddToListDialogViewModel(accountSessions: [first, second]);

        await vm.RefreshAvailableConnectorsAsync();

        var firstSource = Assert.Single(vm.InternetSources, source => source.Connector?.Session == first);
        var secondSource = Assert.Single(vm.InternetSources, source => source.Connector?.Session == second);
        Assert.Same(firstIcon, firstSource.SourceIcon);
        Assert.Same(secondIcon, secondSource.SourceIcon);
    }

    private sealed class FakeAccountSession(AccountSessionStatus status) : IAccountSession
    {
        public object Icon { get; init; } = new DrawingImage();

        public Task<AccountConnectionResult> ConnectAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new AccountConnectionResult { Success = true, AccountId = status.AccountId });

        public int StatusReads { get; private set; }

        public Task<AccountSessionStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            StatusReads++;
            return Task.FromResult(status);
        }

        public Task SignOutAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SyncAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static AccountSessionStatus ConnectedStatus(bool connected = true) => new()
    {
        ProviderId = "jetbrains",
        DisplayName = "JetBrains",
        AccountId = "default",
        AccountEmail = "dev@example.com",
        IsConnected = connected,
        Products = connected
            ?
            [
                new AccountOwnedProduct { Id = "L1", Product = "IntelliJ IDEA Ultimate", Status = "active" },
            ]
            : [],
    };

    private static CatalogDocument AccountFolderDocument() => new()
    {
        Id = "account-folder-jetbrains-default",
        Name = "JetBrains — dev@example.com",
        ParentId = "parent-1",
        Type = CatalogDocumentType.Folder,
        Size = 0,
        ChildrenCount = 0,
        Properties = new PropertiesCollection
        {
            [CatalogDocument.SizeKnownPropertyKey] = false,
            [CatalogAccountReader.ProviderKey] = "jetbrains",
            [CatalogAccountReader.KeyKey] = "default",
            [CatalogAccountReader.EmailKey] = "dev@example.com",
            [CatalogAccountReader.DisplayNameKey] = "JetBrains",
            [CatalogAccountReader.ConnectedKey] = true,
        },
    };

    [Fact]
    public async Task CatalogWithoutFolders_ShowsInlineAddFormEvenWhenSessionConnected()
    {
        using var vm = new AddToListDialogViewModel(accountSessions: [new FakeAccountSession(ConnectedStatus())])
        {
            SourceMode = AddToListSourceMode.FromAccount,
        };
        vm.SetCatalogAccountFolders([]);

        await vm.RefreshAccountsAsync();

        Assert.Empty(vm.AccountChoices);
        Assert.True(vm.ShowAccountEmptyState);
        Assert.False(vm.ShowAccountPicker);
        Assert.NotEmpty(vm.AvailableAccountConnectors);
    }

    [Fact]
    public async Task InternetSourcePicker_OffersConnectedProviderInAnEmptyCatalog()
    {
        using var vm = new AddToListDialogViewModel(
            initialSourceMode: AddToListSourceMode.Internet,
            accountSessions: [new FakeAccountSession(ConnectedStatus())]);
        vm.SetCatalogAccountFolders([]);
        await vm.RefreshAccountsAsync();

        var source = Assert.Single(vm.InternetSources, source => source.DisplayName == "JetBrains");
        Assert.Contains(vm.InternetSources, source => source.Protocol == "sftp");
        vm.SelectedInternetSource = source;

        Assert.True(vm.IsInternetSourceSection);
        Assert.True(vm.IsSourceFromAccount);
        Assert.Same(source.Connector, Assert.Single(vm.VisibleAccountConnectors));
        Assert.Equal("jetbrains", vm.SelectedAccount?.Plan.ProviderId);
        Assert.True(vm.CanConfirm);

        vm.SelectedInternetSource = Assert.Single(vm.InternetSources, source => source.Protocol == "sftp");

        Assert.True(vm.IsSourceInternet);
        Assert.Equal("sftp", vm.InternetProtocol);
        Assert.Null(vm.SelectedAccount);
    }

    [Fact]
    public async Task CatalogWithFolder_ShowsConnectedChoice()
    {
        using var vm = new AddToListDialogViewModel(accountSessions: [new FakeAccountSession(ConnectedStatus())])
        {
            SourceMode = AddToListSourceMode.FromAccount,
        };
        vm.SetCatalogAccountFolders([AccountFolderDocument()]);

        await vm.RefreshAccountsAsync();

        var choice = Assert.Single(vm.AccountChoices);
        Assert.True(choice.Status.IsConnected);
        Assert.True(vm.ShowAccountPicker);
        Assert.False(vm.ShowAccountEmptyState);
        Assert.False(vm.SelectedAccountNeedsSignIn);
        Assert.True(vm.CanConfirm);
    }

    [Fact]
    public async Task CatalogWithFolderButDisconnectedSession_ShowsSignInRequired()
    {
        using var vm = new AddToListDialogViewModel(accountSessions: [new FakeAccountSession(ConnectedStatus(connected: false))])
        {
            SourceMode = AddToListSourceMode.FromAccount,
        };
        vm.SetCatalogAccountFolders([AccountFolderDocument()]);

        await vm.RefreshAccountsAsync();

        var choice = Assert.Single(vm.AccountChoices);
        Assert.False(choice.Status.IsConnected);
        Assert.True(vm.ShowAccountPicker);
        Assert.True(vm.SelectedAccountNeedsSignIn);
        Assert.False(vm.CanConfirm);
        Assert.Equal(LocalizationService.Current.Get(UiKeys.AccountNotSignedIn), vm.ValidationMessage);
        Assert.Null(vm.AccountValidationMessage);
        vm.ConfirmCommand.Execute(null);
        Assert.False(vm.DialogAccepted);
        Assert.Equal(LocalizationService.Current.Get(UiKeys.AccountNotSignedIn), vm.AccountValidationMessage);
    }
}
