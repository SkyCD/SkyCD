using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.SDK.Capabilities.Accounts;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Capabilities;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

/// <summary>One discovered account connector managed from the Add To List From Internet section.</summary>
public partial class AccountConnectorItemViewModel : ObservableObject
{
    private readonly IAccountSession session;

    internal IAccountSession Session => session;

    internal AccountSessionStatus? Status { get; private set; }

    /// <summary>Raised after Connect, Sync or Sign out left this connector in a new state.</summary>
    public event EventHandler? StatusChanged;

    public AccountConnectorItemViewModel(IAccountSession session)
    {
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        providerName = string.Empty;
        stateText = string.Empty;
    }

    [ObservableProperty] private string providerName;

    internal string? ProviderId { get; private set; }

    [ObservableProperty] private bool isConnected;

    [ObservableProperty] private string stateText;

    [ObservableProperty] private string lastSyncedText = string.Empty;

    [ObservableProperty] private string productCountText = string.Empty;

    [ObservableProperty] private string? errorMessage;

    [ObservableProperty] private bool isBusy;

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public bool HasProductCount => !string.IsNullOrWhiteSpace(ProductCountText);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowConnect))]
    [NotifyPropertyChangedFor(nameof(ConnectionStateText))]
    [NotifyPropertyChangedFor(nameof(ShowOfflineSignInHint))]
    [NotifyPropertyChangedFor(nameof(IsManaging))]
    private bool isConnecting;

    public string ConnectionStateText => IsConnecting
        ? LocalizationService.Current.Get(UiKeys.AccountFinishInBrowser)
        : RequiresFolderSignIn ? LocalizationService.Current.Get(UiKeys.AccountNotSignedIn) : StateText;

    public bool IsManaging => IsBusy && !IsConnecting;

    internal bool ManagesRemoteCredentials => session is IRemoteCatalogConnectorProvider provider &&
        provider.Connectors.Any(connector => connector.ManagesCredentials);

    private bool RequiresFolderSignIn => ProviderId == "magix" && !AllowSignOut;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowOfflineSignInHint))]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    private bool isNetworkOnline = true;

    public bool ShowOfflineSignInHint => IsMagixConnector && !IsNetworkOnline && ShowConnect;

    public bool CanConnect => (!IsConnected || RequiresFolderSignIn) && !IsBusy &&
                              (!IsMagixConnector || IsNetworkOnline);

    /// <summary>Sync and sign-out need a signed-in account.</summary>
    public bool CanManage => IsConnected && !IsBusy;

    public bool ShowConnect => (!IsConnected || RequiresFolderSignIn) && !IsConnecting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowConnect))]
    [NotifyPropertyChangedFor(nameof(ShowSignOut))]
    [NotifyPropertyChangedFor(nameof(ShowOfflineSignInHint))]
    [NotifyPropertyChangedFor(nameof(ConnectionStateText))]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    [NotifyCanExecuteChangedFor(nameof(SignOutCommand))]
    private bool allowSignOut = true;

    public bool ShowSignOut => IsConnected && AllowSignOut;
    public bool CanSignOut => CanManage && AllowSignOut;
    internal Func<Task<bool>>? PrepareCatalogSignInAsync { get; set; }
    internal Action? DisconnectFolder { get; set; }
    internal string? AccountConnectedHere { get; private set; }

    public bool ShowSync => IsConnected && ProviderId != "magix";

    public bool ShowStatusDetails => !IsMagixConnector;
    public bool IsMagixConnector => ProviderId == "magix";

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var status = await Task.Run(() => CatalogPropertyProtection.RunForAccountAsync(session,
                () => session.GetStatusAsync(cancellationToken)), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            ApplyStatus(status);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            if (string.IsNullOrEmpty(ProviderName))
            {
                ProviderName = LocalizationService.Current.Get(UiKeys.AccountUnknownProvider);
                StateText = LocalizationService.Current.Get(UiKeys.AccountNotSignedIn);
            }

            ErrorMessage = LocalizationService.Current.Format(UiKeys.AccountStatusError, exception.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanConnect), IncludeCancelCommand = true)]
    private async Task ConnectAsync(CancellationToken cancellationToken)
    {
        IsConnecting = true;
        try
        {
            await RunAsync(async token =>
            {
                if (session is IHasSecretProperties && PrepareCatalogSignInAsync is { } prepare && !await prepare())
                {
                    return false;
                }

                token.ThrowIfCancellationRequested();
                return await CatalogPropertyProtection.RunForAccountAsync(session, () => ConnectAndRefreshAsync(token));
            }, UiKeys.AccountSignInFailed, cancellationToken);
        }
        finally
        {
            IsConnecting = false;
        }
    }

    private async Task<bool> ConnectAndRefreshAsync(CancellationToken token)
    {
        var result = await session.ConnectAsync(token);
        if (!result.Success)
        {
            ErrorMessage = result.Error ?? LocalizationService.Current.Get(UiKeys.AccountSignInFailed);
            return false;
        }

        ApplyStatus(await session.GetStatusAsync(token));
        AccountConnectedHere = Status?.AccountId;
        return true;
    }

    [RelayCommand(CanExecute = nameof(CanManage))]
    private Task SyncAsync() => RunAsync(cancellationToken => CatalogPropertyProtection.RunForAccountAsync(session, async () =>
    {
        await session.SyncAsync(cancellationToken);
        ApplyStatus(await session.GetStatusAsync(cancellationToken));
        return true;
    }), UiKeys.AccountSyncFailed);

    [RelayCommand(CanExecute = nameof(CanSignOut))]
    private Task SignOutAsync() => RunAsync(cancellationToken => CatalogPropertyProtection.RunForAccountAsync(session, async () =>
    {
        if (DisconnectFolder is { } disconnect)
        {
            disconnect();
        }
        else
        {
            await session.SignOutAsync(cancellationToken);
        }

        AccountConnectedHere = null;
        ApplyStatus(await session.GetStatusAsync(cancellationToken));
        return true;
    }), UiKeys.AccountSignOutFailed);

    private async Task RunAsync(Func<CancellationToken, Task<bool>> action, string failureKey,
        CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return;
        }

        ErrorMessage = null;
        IsBusy = true;
        var statusChanged = false;
        try
        {
            statusChanged = await action(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (OperationCanceledException)
        {
            ErrorMessage = LocalizationService.Current.Get(UiKeys.AccountOperationTimedOut);
        }
        catch (Exception exception)
        {
            ErrorMessage = LocalizationService.Current.Format(failureKey, exception.Message);
        }
        finally
        {
            IsBusy = false;
        }

        if (statusChanged)
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ApplyStatus(AccountSessionStatus status)
    {
        Status = status;
        ProviderId = status.ProviderId;
        OnPropertyChanged(nameof(IsMagixConnector));
        OnPropertyChanged(nameof(ShowOfflineSignInHint));
        ConnectCommand.NotifyCanExecuteChanged();
        ProviderName = string.IsNullOrWhiteSpace(status.DisplayName)
            ? LocalizationService.Current.Get(UiKeys.AccountUnknownProvider)
            : status.DisplayName;
        var accountName = string.IsNullOrWhiteSpace(status.AccountEmail) ? status.AccountId : status.AccountEmail;
        IsConnected = status.IsConnected;
        StateText = status.IsConnected
            ? status.ProviderId == "magix" ? accountName : LocalizationService.Current.Format(UiKeys.AccountSignedInAs, accountName)
            : LocalizationService.Current.Get(UiKeys.AccountNotSignedIn);
        LastSyncedText = status.LastSyncedUtc is { } synced
            ? LocalizationService.Current.Format(UiKeys.AccountLastSynced, synced.ToLocalTime().ToString("g"))
            : LocalizationService.Current.Get(UiKeys.AccountNeverSynced);
        ProductCountText = status.IsConnected
            ? LocalizationService.Current.Format(UiKeys.AccountProductCount, status.Products.Count)
            : string.Empty;
        OnPropertyChanged(nameof(HasProductCount));
    }

    partial void OnErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasError));
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(IsManaging));
        ConnectCommand.NotifyCanExecuteChanged();
        SyncCommand.NotifyCanExecuteChanged();
        SignOutCommand.NotifyCanExecuteChanged();
    }

    partial void OnStateTextChanged(string value) => OnPropertyChanged(nameof(ConnectionStateText));

    partial void OnIsConnectedChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowConnect));
        OnPropertyChanged(nameof(ShowOfflineSignInHint));
        OnPropertyChanged(nameof(ShowSignOut));
        OnPropertyChanged(nameof(ShowSync));
        OnPropertyChanged(nameof(ShowStatusDetails));
        ConnectCommand.NotifyCanExecuteChanged();
        SyncCommand.NotifyCanExecuteChanged();
        SignOutCommand.NotifyCanExecuteChanged();
    }
}
