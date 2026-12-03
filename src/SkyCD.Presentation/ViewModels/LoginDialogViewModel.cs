using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Presentation.Operations;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class LoginDialogViewModel : ObservableObject
{
    private readonly SftpHostKeyService? hostKeyOverride;
    private IRemoteCatalogConnector? provider;
    private SftpHostKeyService? HostKeys => hostKeyOverride ?? (provider as ISftpHostKeyProvider)?.HostKeys;
    private RemoteConnectionFields connectionFields;
    private RemoteLocation? location;
    private SftpHostKeyInfo? presentedHostKey;

    public LoginDialogViewModel() : this(DefaultConnector())
    {
    }

    internal LoginDialogViewModel(IRemoteCatalogConnector? provider, SftpHostKeyService? hostKeys = null)
    {
        this.provider = provider;
        connectionFields = GetConnectionFields();
        hostKeyOverride = hostKeys;
        TlsModeIndex = (int)(provider?.DefaultTlsMode ?? RemoteTlsMode.Off);
    }

    private static IRemoteCatalogConnector? DefaultConnector()
    {
        var registry = RemoteCatalogProviderRegistry.Default;
        return registry.Schemes.FirstOrDefault(scheme => scheme != "smb" || OperatingSystem.IsWindows()) is { } scheme
            ? registry.Get(scheme)
            : null;
    }

    public bool CanConfirm => provider?.CanConfirmCredentials(
        new RemoteCredentials(Username, Password, UseAnonymous, AuthMethod, KeyFilePath, KeyFilePassphrase, Domain)) == true;

    public bool IsCredentialEntryEnabled => !UseAnonymous;

    public bool IsSftp => string.Equals(provider?.Scheme, "sftp", StringComparison.OrdinalIgnoreCase);

    public bool IsSmb => string.Equals(provider?.Scheme, "smb", StringComparison.OrdinalIgnoreCase);

    public bool IsFtp =>
        string.Equals(provider?.Scheme, "ftp", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(provider?.Scheme, "ftps", StringComparison.OrdinalIgnoreCase);

    public bool IsWebDav =>
        string.Equals(provider?.Scheme, "webdav", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(provider?.Scheme, "webdavs", StringComparison.OrdinalIgnoreCase);

    public bool IsAnonymousAvailable => connectionFields.HasFlag(RemoteConnectionFields.AnonymousAuthentication);

    public bool HasPrivateKeyAuthentication => connectionFields.HasFlag(RemoteConnectionFields.PrivateKeyAuthentication);

    public bool HasAccountDomain => connectionFields.HasFlag(RemoteConnectionFields.AccountDomain);

    public bool HasTlsMode => connectionFields.HasFlag(RemoteConnectionFields.TlsMode);

    public bool HasSshHostKeyVerification => connectionFields.HasFlag(RemoteConnectionFields.SshHostKeyVerification);

    public bool UsesSharePath => connectionFields.HasFlag(RemoteConnectionFields.SharePath);

    private RemoteConnectionFields GetConnectionFields()
    {
        if (provider is IRemoteConnectionFieldsProvider fieldsProvider)
        {
            return fieldsProvider.GetConnectionFields();
        }

        // Older connectors continue to use the fields previously associated with their schemes.
        return provider?.Scheme.ToLowerInvariant() switch
        {
            "ftp" or "ftps" => RemoteConnectionFields.AnonymousAuthentication | RemoteConnectionFields.TlsMode,
            "sftp" => RemoteConnectionFields.PrivateKeyAuthentication | RemoteConnectionFields.SshHostKeyVerification,
            "smb" => RemoteConnectionFields.AccountDomain | RemoteConnectionFields.SharePath,
            "webdav" or "webdavs" => RemoteConnectionFields.AnonymousAuthentication,
            _ => RemoteConnectionFields.None,
        };
    }

    public bool IsHostKeyTrustAvailable => CanTrustHostKey();

    public bool IsKeyAuthentication => HasPrivateKeyAuthentication && AuthMethodIndex == 1;

    public bool IsPasswordAuthentication => !IsKeyAuthentication;

    public RemoteAuthMethod AuthMethod =>
        IsKeyAuthentication ? RemoteAuthMethod.PrivateKey : RemoteAuthMethod.Password;

    public string[] AuthMethodNames =>
    [
        LocalizationService.Current.Get(UiKeys.Password),
        LocalizationService.Current.Get(UiKeys.PrivateKey),
    ];

    public string[] AnonymousAuthenticationNames =>
    [
        LocalizationService.Current.Get(UiKeys.UsernameAndPassword),
        LocalizationService.Current.Get(UiKeys.AnonymousAccess),
    ];

    public int AnonymousAuthenticationIndex
    {
        get => UseAnonymous ? 1 : 0;
        set => UseAnonymous = value == 1;
    }

    /// <summary>TLS mode chosen in this dialog; the scheme of the address selects the default.</summary>
    public RemoteTlsMode TlsMode => (RemoteTlsMode)TlsModeIndex;

    public string[] TlsModeNames =>
    [
        LocalizationService.Current.Get(UiKeys.TlsOff),
        LocalizationService.Current.Get(UiKeys.TlsExplicit),
        LocalizationService.Current.Get(UiKeys.TlsImplicit),
    ];

    /// <summary>
    /// The address to scan: the parsed location with the port chosen in this dialog and, when the
    /// chosen TLS mode differs from the scheme default, an explicit <c>tls=</c> query parameter.
    /// </summary>
    public string EffectiveAddress
    {
        get
        {
            if (location is null || provider is null)
            {
                return string.Empty;
            }

            var address = new UriBuilder(location.Scheme, location.Host, Port, RemoteLocation.EscapePath(location.Path)).Uri.GetComponents(
                UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped);
            return TlsMode == provider.DefaultTlsMode
                ? address
                : address + "?tls=" + TlsMode switch
                {
                    RemoteTlsMode.Explicit => "explicit",
                    RemoteTlsMode.Implicit => "implicit",
                    _ => "off",
                };
        }
    }

    [ObservableProperty] private string username = string.Empty;

    [ObservableProperty] private string domain = string.Empty;

    [ObservableProperty] private string password = string.Empty;

    [ObservableProperty] private bool useAnonymous;

    [ObservableProperty] private bool dialogAccepted;

    [ObservableProperty] private int authMethodIndex;

    [ObservableProperty] private int tlsModeIndex;

    [ObservableProperty] private string keyFilePath = string.Empty;

    [ObservableProperty] private string keyFilePassphrase = string.Empty;

    [ObservableProperty] private int port = 21;

    [ObservableProperty] private string hostKeyStatus = string.Empty;

    [ObservableProperty] private string? hostKeyFingerprint;

    [ObservableProperty] private bool hostKeyIsTrusted;

    [ObservableProperty] private string hostKeyTrustButtonLabel = string.Empty;

    public static LoginDialogViewModel FromAddress(
        string? address,
        RemoteCatalogProviderRegistry? registry = null,
        SftpHostKeyService? hostKeys = null)
    {
        registry ??= RemoteCatalogProviderRegistry.Default;
        var location = RemoteLocation.Parse(address, registry);
        var viewModel = new LoginDialogViewModel(registry.Get(location.Scheme), hostKeys)
        {
            location = location,
            Port = location.Port,
            TlsModeIndex = (int)location.TlsMode,
        };
        if (RemoteLocation.TryReadUserInfo(address, out var username, out var password))
        {
            viewModel.Username = username;
            viewModel.Password = password;
        }

        if (viewModel.HasSshHostKeyVerification)
        {
            viewModel.RefreshHostKeyState();
        }

        return viewModel;
    }

    internal void SetProtocol(IRemoteCatalogConnector? connector)
    {
        provider = connector;
        connectionFields = GetConnectionFields();
        SetLocation(null);
        TlsModeIndex = (int)(provider?.DefaultTlsMode ?? RemoteTlsMode.Off);
        AuthMethodIndex = 0;
        UseAnonymous = false;
        Domain = string.Empty;
        Username = string.Empty;
        Password = string.Empty;
        KeyFilePath = string.Empty;
        KeyFilePassphrase = string.Empty;
        OnPropertyChanged(nameof(IsFtp));
        OnPropertyChanged(nameof(IsWebDav));
        OnPropertyChanged(nameof(IsSmb));
        OnPropertyChanged(nameof(IsSftp));
        OnPropertyChanged(nameof(IsAnonymousAvailable));
        OnPropertyChanged(nameof(HasPrivateKeyAuthentication));
        OnPropertyChanged(nameof(HasAccountDomain));
        OnPropertyChanged(nameof(HasTlsMode));
        OnPropertyChanged(nameof(HasSshHostKeyVerification));
        OnPropertyChanged(nameof(UsesSharePath));
        OnPropertyChanged(nameof(IsKeyAuthentication));
        OnPropertyChanged(nameof(IsPasswordAuthentication));
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    internal void SetLocation(RemoteLocation? value)
    {
        var endpointChanged = location?.Host != value?.Host || location?.Port != value?.Port;
        location = value;
        Port = value?.Port ?? provider?.DefaultPort ?? 0;
        if (endpointChanged)
        {
            presentedHostKey = null;
            HostKeyFingerprint = null;
            SetHostKeyState(SftpHostKeyState.Unknown);
            if (HasSshHostKeyVerification && value is not null)
            {
                RefreshHostKeyState();
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm()
    {
        DialogAccepted = true;
    }

    private bool CanCheckHostKey() => HasSshHostKeyVerification && HostKeys is not null && location is not null && Port is >= 1 and <= 65535;

    [RelayCommand(CanExecute = nameof(CanCheckHostKey))]
    private async Task CheckHostKeyAsync()
    {
        if (!CanCheckHostKey() || location is null || HostKeys is not { } hostKeys)
        {
            return;
        }

        var host = location.Host;
        var port = Port;
        HostKeyStatus = LocalizationService.Current.Format(TextKeys.HostKeyChecking, host);
        HostKeyFingerprint = null;
        presentedHostKey = null;
        NotifyHostKeyChanged();

        try
        {
            var presented = await Task.Run(() => hostKeys.FetchHostKey(host, port, CancellationToken.None));
            if (location?.Host != host || Port != port)
            {
                return;
            }

            presentedHostKey = presented;
            HostKeyFingerprint = presented.Fingerprint;
            SetHostKeyState(hostKeys.Evaluate(host, port, presented.Fingerprint));
        }
        catch (Exception ex)
        {
            if (location?.Host != host || Port != port)
            {
                return;
            }

            HostKeyIsTrusted = false;
            HostKeyTrustButtonLabel = LocalizationService.Current.Get(UiKeys.TrustHostKey);
            HostKeyStatus = LocalizationService.Current.Format(
                TextKeys.HostKeyCheckFailed, host, SecretSanitizer.Sanitize(ex.Message));
            NotifyHostKeyChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanTrustHostKey))]
    private void TrustHostKey()
    {
        if (location is null || presentedHostKey is null || HostKeys is not { } hostKeys)
        {
            return;
        }

        hostKeys.Trust(location.Host, Port, presentedHostKey);
        SetHostKeyState(SftpHostKeyState.Trusted);
    }

    private bool CanTrustHostKey() => presentedHostKey is not null && !HostKeyIsTrusted;

    private void RefreshHostKeyState()
    {
        if (location is null)
        {
            return;
        }

        var record = HostKeys?.Find(location.Host, Port);
        if (record is null)
        {
            HostKeyFingerprint = null;
            SetHostKeyState(SftpHostKeyState.Unknown);
            return;
        }

        HostKeyFingerprint = record.Fingerprint;
        SetHostKeyState(SftpHostKeyState.Trusted);
    }

    private void SetHostKeyState(SftpHostKeyState state)
    {
        HostKeyIsTrusted = state == SftpHostKeyState.Trusted;
        HostKeyStatus = state switch
        {
            SftpHostKeyState.Trusted => LocalizationService.Current.Get(TextKeys.HostKeyStatusTrusted),
            SftpHostKeyState.Changed => LocalizationService.Current.Get(TextKeys.HostKeyStatusChanged),
            _ => LocalizationService.Current.Get(TextKeys.HostKeyStatusUnknown),
        };
        HostKeyTrustButtonLabel = LocalizationService.Current.Get(
            state == SftpHostKeyState.Changed ? UiKeys.ReplaceHostKey : UiKeys.TrustHostKey);
        NotifyHostKeyChanged();
    }

    private void NotifyHostKeyChanged()
    {
        TrustHostKeyCommand.NotifyCanExecuteChanged();
        CheckHostKeyCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsHostKeyTrustAvailable));
    }

    partial void OnUsernameChanged(string value)
    {
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    partial void OnDomainChanged(string value)
    {
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    partial void OnPasswordChanged(string value)
    {
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    partial void OnUseAnonymousChanged(bool value)
    {
        OnPropertyChanged(nameof(IsCredentialEntryEnabled));
        OnPropertyChanged(nameof(AnonymousAuthenticationIndex));
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    partial void OnAuthMethodIndexChanged(int value)
    {
        OnPropertyChanged(nameof(AuthMethod));
        OnPropertyChanged(nameof(IsKeyAuthentication));
        OnPropertyChanged(nameof(IsPasswordAuthentication));
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    partial void OnTlsModeIndexChanged(int value)
    {
        OnPropertyChanged(nameof(TlsMode));
    }

    partial void OnKeyFilePathChanged(string value)
    {
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    partial void OnKeyFilePassphraseChanged(string value)
    {
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    partial void OnPortChanged(int value)
    {
        presentedHostKey = null;
        HostKeyFingerprint = null;
        if (HasSshHostKeyVerification)
        {
            RefreshHostKeyState();
        }
    }
}
