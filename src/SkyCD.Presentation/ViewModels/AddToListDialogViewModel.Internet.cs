using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.UI.Localization;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.Presentation.ViewModels;

public partial class AddToListDialogViewModel
{
    private readonly RemoteCatalogProviderRegistry InternetProviders;
    private RemoteLocation? internetLocation;

    public IReadOnlyCollection<string> InternetProtocols { get; }
    private IReadOnlyList<AddToListInternetSource> ProtocolSources { get; }

    private IReadOnlyList<AddToListInternetSource> LiveInternetSources { get; }
    private AddToListInternetSource? selectedAccountSource;
    private AddToListInternetSource? selectedLiveInternetSource;

    public IReadOnlyList<AddToListInternetSource> InternetSources { get; private set; }
    public bool HasInternetSources => InternetSources.Count > 0;

    public IEnumerable<IGrouping<string, AddToListInternetSource>> InternetSourceGroups => InternetSources
        .GroupBy(source => source.Protocol is not null || source.LiveSource is not null
            ? UiKeys.InternetSourceNetworkProtocols
            : source.Connector?.ProviderId?.ToLowerInvariant() switch
            {
                "jetbrains" or "microsoft365" => UiKeys.InternetSourceSoftwareShops,
                "steam" or "gog" or "epic" or "epicgames" => UiKeys.InternetSourceGameShops,
                _ => UiKeys.InternetSourceOtherAccounts
            })
        .OrderBy(group => group.Key switch
        {
            UiKeys.InternetSourceNetworkProtocols => 0,
            UiKeys.InternetSourceSoftwareShops => 1,
            UiKeys.InternetSourceGameShops => 2,
            _ => 3
        });


    public AddToListInternetSource? SelectedInternetSource
    {
        get => IsLiveInternetSource ? selectedLiveInternetSource : selectedAccountSource is { } source && IsSourceFromAccount
            ? source
            : ProtocolSources.FirstOrDefault(source => source.Protocol == InternetProtocol);
        set
        {
            if (value is null || value == SelectedInternetSource)
            {
                return;
            }

            selectedAccountSource = value.Connector is null ? null : value;
            selectedLiveInternetSource = value.LiveSource is null ? null : value;
            if (value.LiveSource is not null)
            {
                if (IsLiveInternetSource)
                {
                    RefreshLiveInternetSetup();
                }
                else
                {
                    SourceMode = AddToListSourceMode.LiveInternet;
                }
            }
            else if (value.Protocol is { } protocol)
            {
                InternetProtocol = protocol;
                SourceMode = AddToListSourceMode.Internet;
            }
            else
            {
                SourceMode = AddToListSourceMode.FromAccount;
                if (!IsMagixSource && CanTargetSelectedFolder)
                {
                    TargetPlacement = AddToListTargetPlacement.SelectedFolder;
                }
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(VisibleAccountConnectors));
            OnPropertyChanged(nameof(IsMagixSource));
            OnPropertyChanged(nameof(IsDestinationSectionVisible));
            ApplyAccountChoices(accountChoices);
        }
    }

    private AddToListSourceMode PreferredInternetSourceMode()
    {
        if (selectedLiveInternetSource is not null)
        {
            return AddToListSourceMode.LiveInternet;
        }

        if (selectedAccountSource is not null)
        {
            return AddToListSourceMode.FromAccount;
        }

        if (ProtocolSources.Count == 0 && LiveInternetSources.FirstOrDefault() is { } source)
        {
            selectedLiveInternetSource = source;
            return AddToListSourceMode.LiveInternet;
        }

        return AddToListSourceMode.Internet;
    }

    public string? SelectedInternetAccountId => SelectedInternetSource?.Connector?.ProviderId;

    public void RestoreInternetProtocol(string? protocol)
    {
        if (protocol is not null && LiveInternetSources.FirstOrDefault(source => source.FolderType == protocol) is { } live)
        {
            selectedLiveInternetSource = live;
            return;
        }

        if (protocol is not null && InternetProtocols.Contains(protocol))
        {
            InternetProtocol = protocol;
        }
    }

    public void RestoreInternetAccount(string? providerId)
    {
        if (providerId is null || InternetSources.FirstOrDefault(source =>
                source.Connector?.ProviderId == providerId) is not { } account)
        {
            return;
        }

        if (IsInternetSourceSection)
        {
            SelectedInternetSource = account;
        }
        else
        {
            selectedAccountSource = account;
        }
    }

    public IEnumerable<AccountConnectorItemViewModel> VisibleAccountConnectors =>
        selectedAccountSource?.Connector is { } connector ? [connector] : AvailableAccountConnectors;

    public bool IsMagixSource => IsSourceFromAccount &&
        string.Equals(selectedAccountSource?.Connector?.ProviderId, "magix", StringComparison.OrdinalIgnoreCase);

    public LoginDialogViewModel InternetCredentials { get; }

    public bool UsesBuiltInTlsFields => InternetCredentials.IsFtp;

    [ObservableProperty] private string internetProtocol;

    [ObservableProperty] private string internetHost = string.Empty;

    [ObservableProperty] private string internetPort = string.Empty;

    [ObservableProperty] private string? internetCheckStatus;

    private int internetSettingsRevision;

    [ObservableProperty] private string internetPath = string.Empty;

    public bool IsSmbInternetProtocol => InternetProtocol == "smb";

    public string SuggestedInternetPort => DefaultInternetPort.ToString(CultureInfo.InvariantCulture);

    private int DefaultInternetPort => InternetCredentials.IsFtp
        ? InternetCredentials.TlsMode == RemoteTlsMode.Implicit ? 990 : 21
        : InternetProviders.Find(InternetProtocol)?.DefaultPort ?? 0;

    public RemoteScanOptions CreateInternetScanOptions(
        string? targetParentId,
        ScanTraversalOptions? traversal = null,
        bool includeExtendedInfo = false) =>
        new(InternetCredentials.EffectiveAddress,
            InternetCredentials.ManagesCredentials || InternetCredentials.UseAnonymous ? null : InternetCredentials.Username,
            InternetCredentials.IsCredentialEntryEnabled && InternetCredentials.IsPasswordAuthentication
                ? InternetCredentials.Password
                : null,
            !InternetCredentials.ManagesCredentials && InternetCredentials.UseAnonymous,
            string.IsNullOrWhiteSpace(MediaName) ? null : MediaName,
            targetParentId,
            includeExtendedInfo,
            traversal: traversal,
            authMethod: InternetCredentials.AuthMethod,
            keyFilePath: InternetCredentials.IsCredentialEntryEnabled && InternetCredentials.IsKeyAuthentication
                ? InternetCredentials.KeyFilePath : null,
            keyFilePassphrase: InternetCredentials.IsCredentialEntryEnabled && InternetCredentials.IsKeyAuthentication
                ? InternetCredentials.KeyFilePassphrase : null,
            domain: InternetCredentials.IsCredentialEntryEnabled && IsSmbInternetProtocol ? InternetCredentials.Domain : null)
        {
            PreserveFileTransferPaths = true,
        };

    public void ClearInternetSecrets()
    {
        InternetCredentials.Password = string.Empty;
        InternetCredentials.KeyFilePassphrase = string.Empty;
    }

    public string? FillInternetFromUrl(string? text)
    {
        var address = text?.Trim() ?? string.Empty;
        var schemeEnd = address.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd <= 0 || !Uri.CheckSchemeName(address[..schemeEnd]) ||
            address.Contains('#') || address.Any(char.IsControl))
        {
            return UiKeys.InvalidInternetClipboardUrl;
        }

        var authorityEnd = address.IndexOfAny(['/', '?'], schemeEnd + 3);
        var authorityUrl = authorityEnd < 0 ? address : address[..authorityEnd];
        if (!Uri.TryCreate(authorityUrl, UriKind.Absolute, out var endpoint) ||
            string.IsNullOrEmpty(endpoint.Host) || endpoint.Port == 0)
        {
            return UiKeys.InvalidInternetClipboardUrl;
        }

        RemoteLocation location;
        try
        {
            location = RemoteLocationParser.Parse(address, InternetProviders);
        }
        catch (RemoteSchemeNotSupportedException)
        {
            return UiKeys.UnsupportedInternetClipboardUrl;
        }
        catch (Exception ex) when (ex is RemoteConnectionException or UriFormatException)
        {
            return UiKeys.InvalidInternetClipboardUrl;
        }

        if (!InternetProtocols.Contains(location.Scheme))
        {
            return UiKeys.UnsupportedInternetClipboardUrl;
        }

        if (location.Scheme == "smb" && location.Path == "/")
        {
            return UiKeys.InternetShareRequired;
        }

        if (IsSourceFromAccount)
        {
            selectedAccountSource = null;
            SourceMode = AddToListSourceMode.Internet;
        }

        InternetProtocol = location.Scheme;
        InternetHost = location.Host;
        var authority = authorityUrl[(schemeEnd + 3)..];
        var hostAndPort = authority[(authority.LastIndexOf('@') + 1)..];
        InternetPort = hostAndPort.LastIndexOf(':') > hostAndPort.LastIndexOf(']')
            ? location.Port.ToString(CultureInfo.InvariantCulture)
            : string.Empty;
        InternetPath = location.Path;
        var username = string.Empty;
        var password = string.Empty;
        var hasCredentials = !InternetCredentials.ManagesCredentials &&
            RemoteLocationParser.TryReadUserInfo(address, out username, out password);
        InternetCredentials.AuthMethodIndex = 0;
        InternetCredentials.KeyFilePath = string.Empty;
        InternetCredentials.KeyFilePassphrase = string.Empty;
        InternetCredentials.Domain = string.Empty;
        InternetCredentials.UseAnonymous = !hasCredentials && InternetCredentials.IsAnonymousAvailable;
        InternetCredentials.Username = username;
        InternetCredentials.Password = password;
        InternetCredentials.TlsModeIndex = (int)location.TlsMode;
        return null;
    }

    partial void OnInternetProtocolChanged(string value)
    {
        SetValidationMessage(ValidationTarget.InternetPath, null);
        SetValidationMessage(ValidationTarget.InternetCredentials, null);
        InternetCredentials.SetProtocol(InternetProviders.Find(value));
        OnPropertyChanged(nameof(SelectedInternetSource));
        OnPropertyChanged(nameof(SuggestedInternetPort));
        OnPropertyChanged(nameof(IsSmbInternetProtocol));
        OnPropertyChanged(nameof(UsesBuiltInTlsFields));
        UpdateInternetLocation();
    }

    partial void OnInternetHostChanged(string value) => UpdateInternetLocation();

    partial void OnInternetPortChanged(string value) => UpdateInternetLocation();

    partial void OnInternetPathChanged(string value) => UpdateInternetLocation();

    private void OnInternetCredentialsChanged(object? sender, EventArgs e) => UpdateInternetValidation();

    private void OnInternetCredentialPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LoginDialogViewModel.TlsMode))
        {
            OnPropertyChanged(nameof(SuggestedInternetPort));
            UpdateInternetLocation();
        }
    }

    private void UpdateInternetValidation()
    {
        internetSettingsRevision++;
        InternetCheckStatus = null;
        CheckInternetConnectionCommand.NotifyCanExecuteChanged();
        RecomputeValidation();
    }

    private bool CanCheckInternetConnection() =>
        IsSourceInternet;

    [RelayCommand(CanExecute = nameof(CanCheckInternetConnection))]
    private async Task CheckInternetConnectionAsync(CancellationToken cancellationToken)
    {
        if (!CanCheckInternetConnection())
        {
            return;
        }

        var failures = GetInternetValidationFailures().ToArray();
        RefreshValidationMessages(failures,
            [ValidationTarget.InternetAddress, ValidationTarget.InternetPort, ValidationTarget.InternetPath,
                ValidationTarget.InternetCredentials]);
        if (failures.Length > 0)
        {
            return;
        }

        var revision = internetSettingsRevision;
        var options = CreateInternetScanOptions(null);
        InternetCheckStatus = LocalizationService.Current.Get(UiKeys.InternetChecking);
        string statusKey;
        try
        {
            if (InternetCredentials.NeedsCatalogPassword && PrepareCatalogSignInAsync is { } prepare && !await prepare())
            {
                InternetCheckStatus = null;
                return;
            }

            var location = RemoteLocationParser.Parse(options.Address, InternetProviders);
            var connector = InternetProviders.Get(location.Scheme);
            await RemoteCatalogScanner.RunWithAuthenticationAsync(connector, location, () => Task.Run(() =>
            {
                using var session = connector.ManagesCredentials
                    ? connector.Connect(location, cancellationToken)
                    : connector.Connect(location,
                        new RemoteCredentials(options.Username, options.Password, options.Anonymous, options.AuthMethod,
                            options.KeyFilePath, options.KeyFilePassphrase, options.Domain), cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                return session.ListDirectory(location.Path);
            }, cancellationToken), allowCredentialRequest: true, requestCredentials: false, cancellationToken);
            statusKey = UiKeys.InternetCheckSucceeded;
        }
        catch (OperationCanceledException)
        {
            if (revision == internetSettingsRevision)
            {
                InternetCheckStatus = null;
            }

            return;
        }
        catch (RemoteAuthenticationException)
        {
            statusKey = UiKeys.InternetCheckAuthenticationFailed;
        }
        catch (Exception)
        {
            statusKey = UiKeys.InternetCheckFailed;
        }

        if (!cancellationToken.IsCancellationRequested && revision == internetSettingsRevision)
        {
            InternetCheckStatus = LocalizationService.Current.Get(statusKey);
        }
    }

    private void UpdateInternetLocation()
    {
        internetLocation = null;
        var host = InternetHost.Trim();
        if (InternetProviders.Find(InternetProtocol) is not null &&
            Uri.CheckHostName(host) != UriHostNameType.Unknown && TryGetInternetPort(out var port))
        {
            var path = RemoteLocationParser.EscapePath(InternetPath.TrimStart('/'));
            try
            {
                var address = new UriBuilder(InternetProtocol, host, port, path).Uri.AbsoluteUri;
                internetLocation = RemoteLocationParser.Parse(address, InternetProviders);
            }
            catch (Exception ex) when (ex is RemoteConnectionException or UriFormatException)
            {
                // The form reports a static validation message.
            }
        }

        InternetCredentials.SetLocation(internetLocation);
        UpdateInternetValidation();
    }

    private bool TryGetInternetPort(out int port)
    {
        if (string.IsNullOrEmpty(InternetPort))
        {
            port = DefaultInternetPort;
            return port > 0;
        }

        return int.TryParse(InternetPort, NumberStyles.None, CultureInfo.InvariantCulture, out port) &&
            port is >= 1 and <= 65535;
    }

    private IEnumerable<(ValidationTarget Target, string Message)> GetInternetValidationFailures()
    {
        var validPort = TryGetInternetPort(out _);
        if (string.IsNullOrWhiteSpace(InternetHost))
        {
            yield return (ValidationTarget.InternetAddress,
                LocalizationService.Current.Get(TextKeys.AddressIsRequiredForInternetSource));
        }
        else if (Uri.CheckHostName(InternetHost.Trim()) == UriHostNameType.Unknown ||
            (validPort && internetLocation is null))
        {
            yield return (ValidationTarget.InternetAddress, LocalizationService.Current.Get(UiKeys.InvalidInternetHost));
        }

        if (!validPort)
        {
            yield return (ValidationTarget.InternetPort, LocalizationService.Current.Get(UiKeys.InvalidInternetPort));
        }

        if (IsSmbInternetProtocol && (internetLocation?.Path ?? InternetPath.Trim()).Trim('/').Length == 0)
        {
            yield return (ValidationTarget.InternetPath, LocalizationService.Current.Get(UiKeys.InternetShareRequired));
        }

        if (!InternetCredentials.CanConfirm)
        {
            yield return (ValidationTarget.InternetCredentials,
                LocalizationService.Current.Get(UiKeys.InternetCredentialsRequired));
        }
    }
}
