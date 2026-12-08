using System;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities;
using SkyCD.UI.Localization;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.Presentation.ViewModels;

public partial class LoginDialogViewModel : ObservableObject, IRemoteConnectionTlsSettings, IRemoteConnectionEndpoint
{
    private IRemoteCatalogConnector? provider;
    private RemoteLocation? location;

    public LoginDialogViewModel() : this(DefaultConnector())
    {
    }

    internal LoginDialogViewModel(IRemoteCatalogConnector? provider)
    {
        this.provider = provider;
        TlsModeIndex = (int)(provider?.DefaultTlsMode ?? RemoteTlsMode.Off);
    }

    private static IRemoteCatalogConnector? DefaultConnector()
    {
        var registry = RemoteCatalogProviderRegistry.Default;
        return registry.Schemes.FirstOrDefault() is { } scheme
            ? registry.Get(scheme)
            : null;
    }

    public bool ManagesCredentials => provider?.ManagesCredentials == true;

    public bool NeedsCatalogPassword => ManagesCredentials && provider is IHasSecretProperties;

    public bool CanConfirm => ManagesCredentials || provider?.CanConfirmCredentials(
        new RemoteCredentials(Username, Password, UseAnonymous, AuthMethod, KeyFilePath, KeyFilePassphrase, Domain)) == true;

    public bool IsCredentialEntryEnabled => !ManagesCredentials && !UseAnonymous;

    public bool IsSftp => string.Equals(provider?.Scheme, "sftp", StringComparison.OrdinalIgnoreCase);

    public bool IsSmb => string.Equals(provider?.Scheme, "smb", StringComparison.OrdinalIgnoreCase);

    public bool IsFtp =>
        string.Equals(provider?.Scheme, "ftp", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(provider?.Scheme, "ftps", StringComparison.OrdinalIgnoreCase);

    public bool IsWebDav =>
        string.Equals(provider?.Scheme, "webdav", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(provider?.Scheme, "webdavs", StringComparison.OrdinalIgnoreCase);

    public bool IsAnonymousAvailable => !ManagesCredentials && (IsFtp || IsWebDav);

    public string Host => location?.Host ?? string.Empty;

    public bool IsKeyAuthentication => IsSftp && AuthMethodIndex == 1;

    public bool IsPasswordAuthentication => !IsKeyAuthentication;

    public RemoteAuthMethod AuthMethod =>
        AuthMethodIndex == 1 ? RemoteAuthMethod.PrivateKey : RemoteAuthMethod.Password;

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

            var address = new UriBuilder(location.Scheme, location.Host, Port, RemoteLocationParser.EscapePath(location.Path)).Uri.GetComponents(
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

    public static LoginDialogViewModel FromAddress(
        string? address,
        RemoteCatalogProviderRegistry? registry = null)
    {
        registry ??= RemoteCatalogProviderRegistry.Default;
        var location = RemoteLocationParser.Parse(address, registry);
        var viewModel = new LoginDialogViewModel(registry.Get(location.Scheme))
        {
            location = location,
            Port = location.Port,
            TlsModeIndex = (int)location.TlsMode,
        };
        if (!viewModel.ManagesCredentials && RemoteLocationParser.TryReadUserInfo(address, out var username, out var password))
        {
            viewModel.Username = username;
            viewModel.Password = password;
        }

        return viewModel;
    }

    internal void SetProtocol(IRemoteCatalogConnector? connector)
    {
        provider = connector;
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
        OnPropertyChanged(nameof(IsCredentialEntryEnabled));
        OnPropertyChanged(nameof(ManagesCredentials));
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    internal void SetLocation(RemoteLocation? value)
    {
        location = value;
        Port = value?.Port ?? provider?.DefaultPort ?? 0;
        OnPropertyChanged(nameof(Host));
    }

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm()
    {
        DialogAccepted = true;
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
}
