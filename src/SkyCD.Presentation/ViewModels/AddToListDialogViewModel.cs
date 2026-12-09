using Avalonia.Controls;
using Avalonia.Media;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.Documents;
using SkyCD.Presentation.Accounts;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Capabilities.Accounts;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities;
using SkyCD.UI.Capture;
using SkyCD.UI.Localization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.SDK.Services;

namespace SkyCD.Presentation.ViewModels;

public partial class AddToListDialogViewModel : ObservableObject, IDisposable
{
    private readonly IMediaDriveProvider driveProvider;
    private readonly IReadOnlyList<IAccountSession> accountSessions;
    private readonly IDisposable localizationSubscription;
    private bool isDisposed;

    public AddToListDialogViewModel(
        IMediaDriveProvider? driveProvider = null,
        AddToListSourceMode initialSourceMode = AddToListSourceMode.Media,
        IReadOnlyList<LocationItemViewModel>? locationOptions = null,
        IReadOnlyList<IAccountSession>? accountSessions = null,
        IReadOnlyList<ISourceFactoryPluginCapability>? captureProviders = null,
        RemoteCatalogProviderRegistry? internetProviders = null,
        bool deferDriveEnumeration = false,
        IReadOnlyList<MediaDriveInfo>? initialDrives = null,
        IReadOnlyList<AddToListInternetSource>? liveInternetSources = null,
        IReadOnlyList<AddToListCaptureSource>? liveCaptureSources = null)
    {
        this.driveProvider = driveProvider ?? new SystemMediaDriveProvider();
        this.accountSessions = accountSessions ?? [];
        InternetProviders = internetProviders ?? RemoteCatalogProviderRegistry.Default;
        InternetProtocols = InternetProviders.ManualSchemes;
        ProtocolSources = InternetProtocols.Select(protocol => new AddToListInternetSource(
            protocol, protocol, SourceIcon: ReadIcon(() => InternetProviders.Get(protocol).Icon))).ToArray();
        LiveInternetSources = liveInternetSources ?? [];
        InternetSources = ProtocolSources.Concat(LiveInternetSources).ToArray();
        internetProtocol = InternetProtocols.FirstOrDefault() ?? string.Empty;
        InternetCredentials = new LoginDialogViewModel(InternetProviders.Find(internetProtocol));
        IsLoadingDrives = deferDriveEnumeration && initialDrives is null;
        if (!deferDriveEnumeration)
        {
            this.driveProvider.DrivesChanged += OnDrivesChanged;
        }
        SetLocationChoices(locationOptions ?? []);

        CaptureSourceOptions = (captureProviders ?? [])
            .Select(provider => new AddToListCaptureSource(provider.ProviderId, provider.DisplayName, LegacyProvider: provider))
            .Concat(liveCaptureSources ?? [])
            .ToArray();

        RefreshLocationChoiceLabels();
        SelectedLocation = LocationChoices[0];
        if (!IsLoadingDrives)
        {
            ApplyDrives(initialDrives ?? this.driveProvider.GetSupportedDrives());
        }

        SourceMode = initialSourceMode == AddToListSourceMode.Media && !CanUseMedia
            ? AddToListSourceMode.Folder
            : initialSourceMode;
        SelectedCaptureOption = CaptureSourceOptions.FirstOrDefault();

        InternetCredentials.ConfirmCommand.CanExecuteChanged += OnInternetCredentialsChanged;
        InternetCredentials.PropertyChanged += OnInternetCredentialPropertyChanged;
        RecomputeValidation();
        localizationSubscription = LocalizationObserver.Observe(this, static vm =>
        {
            vm.RecomputeValidation();
            vm.RefreshValidationMessages(vm.FindValidationFailures(), vm.validationMessages.Keys.ToArray());
            vm.RefreshLocationChoiceLabels();
            vm.OnPropertyChanged(nameof(vm.InternetSourceGroups));
            vm.OnPropertyChanged(nameof(vm.SelectedInternetSource));
            vm.OnPropertyChanged(nameof(vm.TargetParentDescription));
            vm.OnPropertyChanged(nameof(vm.HasTargetParentDescription));
        });
    }

    public ObservableCollection<MediaDriveInfo> AvailableDrives { get; } = [];

    /// <summary>Location picker choices; the first entry is the empty "(Unassigned)" choice.</summary>
    public ObservableCollection<LocationItemViewModel> LocationChoices { get; } =
    [
        new(string.Empty, string.Empty)
    ];

    [ObservableProperty]
    private LocationItemViewModel? selectedLocation;

    /// <summary>
    /// The picked location id, or null when "(Unassigned)" is selected. The picker binds through
    /// <see cref="SelectedLocation"/>, which keeps this value in sync in both directions.
    /// </summary>
    public string? SelectedLocationId
    {
        get => string.IsNullOrEmpty(SelectedLocation?.LocationId) ? null : SelectedLocation!.LocationId;
        set
        {
            SelectedLocation = LocationChoices.FirstOrDefault(choice =>
                string.Equals(choice.LocationId, value ?? string.Empty, StringComparison.Ordinal))
                ?? LocationChoices[0];
        }
    }

    partial void OnSelectedLocationChanged(LocationItemViewModel? value) =>
        OnPropertyChanged(nameof(SelectedLocationId));

    public void SetLocationChoices(IReadOnlyList<LocationItemViewModel> options)
    {
        foreach (var option in options)
        {
            LocationChoices.Add(option);
        }

        OnPropertyChanged(nameof(IsLocationPickerVisible));
        OnPropertyChanged(nameof(IsScannedPathNoteVisible));
    }

    private void RefreshLocationChoiceLabels()
    {
        LocationChoices[0].Name = LocalizationService.Current.Get(UiKeys.LocationNone);
    }

    [ObservableProperty] private MediaDriveInfo? selectedDrive;

    [ObservableProperty] private bool isCatalogLocked;

    partial void OnIsCatalogLockedChanged(bool value) => RecomputeValidation();

    public bool CanConfirm =>
        CanAttemptConfirm &&
        string.IsNullOrWhiteSpace(ValidationMessage) &&
        (!IsSourceFromAccount || SelectedAccount is { Status.IsConnected: true });

    private bool CanAttemptConfirm =>
        !IsCatalogLocked &&
        (!IsSourceMedia || !IsLoadingDrives) &&
        (!IsTargetSelectedFolder || CanTargetSelectedFolder) &&
        (!IsMagixSource || selectedAccountSource?.Connector is { ShowSignOut: true });

    partial void OnIsLoadingDrivesChanged(bool value) => ConfirmCommand.NotifyCanExecuteChanged();

    /// <summary>Every discovered connector shown inline so accounts are managed without leaving the dialog.</summary>
    public ObservableCollection<AccountConnectorItemViewModel> AvailableAccountConnectors { get; } = [];

    /// <summary>True when the dialog was given the open catalog's account folders.</summary>
    public bool HasCatalogAccountFilter => catalogAccountFolders is not null;
    public Action<string>? DisconnectAccountFolder { get; set; }

    /// <summary>True when the picked account folder exists but its token is missing.</summary>
    public bool SelectedAccountNeedsSignIn => SelectedAccount is { Status.IsConnected: false };

    private IReadOnlyList<CatalogAccountDescriptor>? catalogAccountFolders;

    public bool IsSourceMedia => SourceMode == AddToListSourceMode.Media;

    public bool IsSourceFolder => SourceMode == AddToListSourceMode.Folder;

    public bool IsInternetSourceSection => IsSourceInternet || IsSourceFromAccount || IsLiveInternetSource;

    public bool IsSourceInternet => SourceMode == AddToListSourceMode.Internet;

    public bool IsSourceTitleOnly => SourceMode == AddToListSourceMode.TitleOnly;

    public bool IsSourceFromAccount => SourceMode == AddToListSourceMode.FromAccount;

    public bool IsSourceCapture => SourceMode == AddToListSourceMode.CaptureSource;

    /// <summary>Plugin-provided capture source types; the button only appears while at least one is enabled.</summary>
    public IReadOnlyList<AddToListCaptureSource> CaptureSourceOptions { get; }

    [ObservableProperty] private AddToListCaptureSource? selectedCaptureOption;

    partial void OnSelectedCaptureOptionChanged(AddToListCaptureSource? value)
    {
        if (!ReferenceEquals(SelectedCaptureProvider, value?.LegacyProvider))
        {
            SelectedCaptureProvider = value?.LegacyProvider;
        }
        else
        {
            RefreshCaptureProvider(value?.LegacyProvider);
        }
    }

    [ObservableProperty] private ISourceFactoryPluginCapability? selectedCaptureProvider;

    public ObservableCollection<SourceKind> CaptureKinds { get; } = [];

    [ObservableProperty] private SourceKind? selectedCaptureKind;

    public ObservableCollection<SourceDevice> CaptureDevices { get; } = [];

    [ObservableProperty] private SourceDevice? selectedCaptureDevice;

    [ObservableProperty] private string captureLocation = string.Empty;

    [ObservableProperty] private string captureDestination = string.Empty;

    [ObservableProperty] private string captureLabel = string.Empty;

    partial void OnCaptureLabelChanged(string value) => RecomputeValidation();

    /// <summary>Inline feedback for device enumeration and preview failures, never a modal dialog.</summary>
    [ObservableProperty] private string? captureMessage;

    [ObservableProperty] private bool isCapturePreviewRunning;

    public string? CatalogPath { get; set; }
    internal ILiveSource? CaptureLiveSource => SelectedCaptureOption?.LiveSource ?? (
        SelectedCaptureProvider is ILiveSource { Type: LiveSourceType.SourceFactory } source &&
        SelectedCaptureKind is { } kind && source.SupportedFolderTypes.Contains(kind.Id, StringComparer.Ordinal)
            ? source
            : null);

    internal string CaptureSourceDisplayName => SelectedCaptureOption?.DisplayName ?? string.Empty;

    internal bool CaptureSettingsNeedPassword => CaptureLiveSource is IHasSecretProperties protectedSource
        ? acceptedCaptureSettings?.Any(setting => setting.Value is not null &&
            protectedSource.SecretPropertiesNames.Contains(setting.Key, StringComparer.OrdinalIgnoreCase)) == true
        : SelectedCaptureProvider is IHasSecretProperties { SecretPropertiesNames.Length: > 0 };

    public bool HasCaptureSetup => CaptureLiveSource is not null && (!captureSetupOmitted || SelectedCaptureOption?.LiveSource is not null);
    public bool ShowLegacyCaptureFields => !HasCaptureSetup;
    [ObservableProperty] private object? captureSetupContent;
    private PluginConfigurationPage? captureSetupPage;
    private bool captureSetupOmitted;
    private CancellationTokenSource? captureSetupCancellation;
    private Task? captureSetupTask;
    private IReadOnlyDictionary<string, string?>? acceptedCaptureSettings;

    public Task LoadCaptureSetupAsync()
    {
        if (isDisposed || !IsSourceCapture || CaptureLiveSource is not { } source)
            return Task.CompletedTask;
        if (captureSetupTask is not null) return captureSetupTask;
        var cancellation = new CancellationTokenSource();
        captureSetupCancellation = cancellation;
        captureSetupTask = LoadCaptureSetupCoreAsync(source, SelectedCaptureKind!.Id, CaptureSourceDisplayName, cancellation.Token);
        return captureSetupTask;
    }

    private async Task LoadCaptureSetupCoreAsync(ILiveSource source, string folderType, string displayName, CancellationToken token)
    {
        PluginConfigurationPage? created = null;
        try
        {
            var parentId = CanTargetSelectedFolder && TargetParentId != DropDestination.LibraryRootId
                ? TargetParentId
                : null;
            created = await source.GetFormFieldsForCreateAsync(folderType, CatalogPath, parentId, token);
            if (token.IsCancellationRequested || isDisposed) return;
            if (created is null)
            {
                captureSetupOmitted = true;
                RefreshCaptureKind();
                return;
            }

            if (created.Content is not Control view || view is Window)
            {
                CaptureMessage = LocalizationService.Current.Format(TextKeys.PluginConfigurationPageNotEmbeddable, displayName);
                return;
            }
            captureSetupPage = created;
            CaptureSetupContent = view;
            created = null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!token.IsCancellationRequested && !isDisposed)
                CaptureMessage = LocalizationService.Current.Format(TextKeys.PluginConfigurationPageUnavailable, displayName);
        }
        finally
        {
            DisposeSourceSetupPage(created);
        }
    }

    private static void DisposeSourceSetupPage(PluginConfigurationPage? page)
    {
        try { page?.Dispose(); }
        catch (Exception) { /* Plugin cleanup must not prevent the host from closing. */ }
    }

    private void ReleaseCaptureSetup()
    {
        var cancellation = captureSetupCancellation;
        captureSetupCancellation = null;
        try { cancellation?.Cancel(); }
        catch (Exception) { /* A plugin cancellation callback must not prevent cleanup. */ }
        CaptureSetupContent = null;
        DisposeSourceSetupPage(captureSetupPage);
        captureSetupPage = null;
        captureSetupTask = null;
        cancellation?.Dispose();
    }

    public async Task<bool> PrepareCaptureSetupAsync(CancellationToken cancellationToken = default)
    {
        if (!HasCaptureSetup) return true;
        if (acceptedCaptureSettings is not null) return true;
        var option = SelectedCaptureOption;
        var pending = LoadCaptureSetupAsync();
        await pending;
        if (!ReferenceEquals(option, SelectedCaptureOption) || !ReferenceEquals(pending, captureSetupTask)) return false;
        if (captureSetupOmitted) return CanConfirm;
        if (isDisposed || captureSetupPage is not { } page || captureSetupCancellation is not { } lifetime)
            return false;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        var token = cancellation.Token;
        try
        {
            var result = await page.AcceptAsync(token);
            if (token.IsCancellationRequested || isDisposed || !ReferenceEquals(page, captureSetupPage)) return false;
            if (!result.Success || result.Canceled)
            {
                CaptureMessage = result.Error ?? LocalizationService.Current.Format(
                    result.Canceled ? TextKeys.PluginConfigurationCanceled : TextKeys.PluginConfigurationRejected, CaptureSourceDisplayName);
                return false;
            }
            acceptedCaptureSettings = new Dictionary<string, string?>(result.Settings);
            CaptureMessage = null;
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        catch (Exception)
        {
            if (!token.IsCancellationRequested && !isDisposed)
                CaptureMessage = LocalizationService.Current.Format(TextKeys.PluginConfigurationRejected, CaptureSourceDisplayName);
            return false;
        }
    }

    public bool HasCaptureProviders => CaptureSourceOptions.Count > 0;

    public bool IsCaptureProviderPickerVisible => IsSourceCapture && CaptureSourceOptions.Count > 1;

    public bool ShowCaptureDevicePicker => IsSourceCapture && !HasCaptureSetup && SelectedCaptureKind?.UseDevicePicker == true;

    public bool ShowCaptureFilePicker => IsSourceCapture && !HasCaptureSetup && SelectedCaptureKind?.UseFilePicker == true;

    public bool ShowCaptureLocationField =>
        IsSourceCapture && !HasCaptureSetup && SelectedCaptureKind is { UseDevicePicker: false, UseFilePicker: false };

    public string CaptureLocationLabel => SelectedCaptureKind?.LocationLabel ?? string.Empty;
    private ICaptureUrlExamples? loadedCaptureUrlProvider;
    private IReadOnlyList<CaptureUrlOption>? loadedCaptureUrls;
    private bool loadingCaptureUrls;

    public IReadOnlyList<CaptureUrlOption> CaptureUrlExamples =>
        ShowCaptureLocationField && SelectedCaptureProvider is ICaptureUrlExamples examples
            ? (ReferenceEquals(loadedCaptureUrlProvider, examples) ? loadedCaptureUrls : null)
              ?? examples.CaptureUrlExamples
            : [];
    public bool HasCaptureUrlExamples => CaptureUrlExamples.Count > 0;
    public string? CaptureUrlDirectoryAttribution =>
        loadedCaptureUrlProvider is { } provider && ReferenceEquals(provider, SelectedCaptureProvider) &&
        loadedCaptureUrls is { } urls && urls.Count > provider.CaptureUrlExamples.Count
            ? provider.CaptureUrlDirectoryAttribution
            : null;

    public async Task LoadCaptureUrlExamplesAsync()
    {
        if (loadingCaptureUrls || SelectedCaptureProvider is not ICaptureUrlExamples examples)
        {
            return;
        }

        loadingCaptureUrls = true;
        try
        {
            var urls = await examples.LoadCaptureUrlExamplesAsync();
            if (isDisposed || !ReferenceEquals(SelectedCaptureProvider, examples))
            {
                return;
            }

            loadedCaptureUrlProvider = examples;
            loadedCaptureUrls = urls;
            OnPropertyChanged(nameof(CaptureUrlExamples));
            OnPropertyChanged(nameof(HasCaptureUrlExamples));
            OnPropertyChanged(nameof(CaptureUrlDirectoryAttribution));
        }
        catch (Exception)
        {
            // The editable field and bundled public examples remain available if a directory is unavailable.
        }
        finally
        {
            loadingCaptureUrls = false;
        }
    }

    public ObservableCollection<AddToListAccountChoice> AccountChoices { get; } = [];

    [ObservableProperty] private AddToListAccountChoice? selectedAccount;

    public bool HasConnectedAccounts => AccountChoices.Any(choice => choice.Status.IsConnected);

    /// <summary>"From account" with no account folders explains itself and hosts the inline add form.</summary>
    public bool ShowAccountEmptyState => IsSourceFromAccount && AccountChoices.Count == 0;

    public bool ShowAccountPicker => IsSourceFromAccount && !IsMagixSource && AccountChoices.Count > 0;

    public bool ShowAccountNoProducts => ShowAccountPicker && SelectedAccount is { Products.Count: 0 };

    /// <summary>Capture sources use their own name field.</summary>
    public bool IsNameEntryVisible => !IsSourceCapture;

    /// <summary>An account folder always lands under the chosen destination.</summary>
    public bool IsDestinationSectionVisible => !IsSourceCapture && (!IsSourceFromAccount || IsMagixSource);

    public bool CanUseMedia => IsLoadingDrives || AvailableDrives.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseMedia))]
    private bool isLoadingDrives;

    [ObservableProperty]
    private bool isLoadingAccounts;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLocationPickerVisible))]
    private bool isLoadingLocations;

    private bool refreshingDrives;

    /// <summary>True when at least one storage location is defined beyond the empty choice.</summary>
    public bool HasDefinedLocations => LocationChoices.Count > 1;

    /// <summary>
    /// The location picker applies to media roots created from a drive or a title-only entry, and only
    /// when a storage location actually exists to pick; otherwise the picker stays hidden entirely.
    /// </summary>
    public bool IsLocationPickerVisible =>
        SourceMode is AddToListSourceMode.Media or AddToListSourceMode.TitleOnly && (IsLoadingLocations || HasDefinedLocations);

    /// <summary>
    /// Folder and Internet entries keep the scanned source path, so no separate location is offered;
    /// the dialog explains that where the picker is absent. The note only appears when locations
    /// exist at all: with no defined locations the picker is hidden everywhere and there is no
    /// asymmetry to explain, which also keeps the fixed dialog height the layout gates pin.
    /// </summary>
    public bool IsScannedPathNoteVisible =>
        HasDefinedLocations && SourceMode is AddToListSourceMode.Folder or AddToListSourceMode.Internet;

    public bool IsTargetSelectedFolder => TargetPlacement == AddToListTargetPlacement.SelectedFolder;

    public bool IsTargetNewMedia => TargetPlacement == AddToListTargetPlacement.NewMedia;

    public bool CanTargetSelectedFolder { get; private set; } = true;

    /// <summary>
    /// Catalog container chosen before the dialog opened (a drop target or the tree selection).
    /// Captured up front so the destination cannot drift while the dialog is open.
    /// </summary>
    public string? TargetParentId { get; private set; }

    [ObservableProperty] private string? targetParentName;

    public string? TargetParentDescription => string.IsNullOrWhiteSpace(TargetParentName)
        ? null
        : LocalizationService.Current.Format(UiKeys.DropTargetFormat, TargetParentName);

    public bool HasTargetParentDescription =>
        IsTargetSelectedFolder && !string.IsNullOrWhiteSpace(TargetParentDescription);

    public void SetTargetParent(string? parentId, string? displayName, bool canAdd = true)
    {
        TargetParentId = string.IsNullOrWhiteSpace(parentId) ? DropDestination.LibraryRootId : parentId;
        TargetParentName = displayName;
        CanTargetSelectedFolder = canAdd;
        OnPropertyChanged(nameof(CanTargetSelectedFolder));
        if (!canAdd)
        {
            TargetPlacement = AddToListTargetPlacement.NewMedia;
        }

        UpdateAccountSignOutVisibility();
        RecomputeValidation();
    }

    partial void OnTargetParentNameChanged(string? value)
    {
        OnPropertyChanged(nameof(TargetParentDescription));
        OnPropertyChanged(nameof(HasTargetParentDescription));
    }

    [ObservableProperty] private AddToListSourceMode sourceMode = AddToListSourceMode.Media;

    [ObservableProperty] private AddToListTargetPlacement targetPlacement = AddToListTargetPlacement.SelectedFolder;

    [ObservableProperty] private bool includeMediaInfo = true;

    [ObservableProperty] private string mediaName = string.Empty;

    [ObservableProperty] private string sourceValue = string.Empty;

    [ObservableProperty] private bool dialogAccepted;

    [ObservableProperty] private string? validationMessage;

    public void RefreshDrives() => ApplyDrives(driveProvider.GetSupportedDrives());

    public async Task RefreshDrivesAsync()
    {
        if (refreshingDrives || isDisposed)
        {
            return;
        }

        refreshingDrives = true;
        try
        {
            var drives = await Task.Run(driveProvider.GetSupportedDrives);
            if (!isDisposed)
            {
                IsLoadingDrives = false;
                ApplyDrives(drives);
            }
        }
        finally
        {
            refreshingDrives = false;
        }
    }

    private void ApplyDrives(IReadOnlyList<MediaDriveInfo> newDrives)
    {
        var couldUseMedia = CanUseMedia;
        if (AreDrivesEqual(AvailableDrives, newDrives) && (CanUseMedia || !IsSourceMedia))
        {
            return;
        }

        var previousSelected = SelectedDrive;

        for (var i = AvailableDrives.Count - 1; i >= 0; i--)
        {
            var existing = AvailableDrives[i];
            if (!newDrives.Any(d => string.Equals(d.Name, existing.Name, StringComparison.OrdinalIgnoreCase)))
            {
                AvailableDrives.RemoveAt(i);
            }
        }

        for (var i = 0; i < newDrives.Count; i++)
        {
            var target = newDrives[i];
            var existingIndex = -1;
            for (var j = 0; j < AvailableDrives.Count; j++)
            {
                if (string.Equals(AvailableDrives[j].Name, target.Name, StringComparison.OrdinalIgnoreCase))
                {
                    existingIndex = j;
                    break;
                }
            }

            if (existingIndex < 0)
            {
                if (i < AvailableDrives.Count)
                {
                    AvailableDrives.Insert(i, target);
                }
                else
                {
                    AvailableDrives.Add(target);
                }
            }
            else
            {
                if (AvailableDrives[existingIndex] != target)
                {
                    AvailableDrives[existingIndex] = target;
                }

                if (existingIndex != i)
                {
                    AvailableDrives.Move(existingIndex, i);
                }
            }
        }

        if (previousSelected is not null)
        {
            var matching = AvailableDrives.FirstOrDefault(d => string.Equals(d.Name, previousSelected.Name, StringComparison.OrdinalIgnoreCase));
            if (matching is not null)
            {
                SelectedDrive = matching;
            }
            else
            {
                SelectedDrive = AvailableDrives.Count > 0 ? AvailableDrives[0] : null;
            }
        }
        else
        {
            SelectedDrive = AvailableDrives.Count > 0 ? AvailableDrives[0] : null;
        }

        if (couldUseMedia != CanUseMedia)
        {
            OnPropertyChanged(nameof(CanUseMedia));
        }

        if (!CanUseMedia && SourceMode == AddToListSourceMode.Media)
        {
            SourceMode = AddToListSourceMode.Folder;
        }

        RecomputeValidation();
    }

    /// <summary>
    /// Gives the dialog the open catalog's documents. The account list is derived from the account
    /// folders in this catalog, so a different catalog starts empty even when the machine holds
    /// connected sessions elsewhere. Null clears the filter (legacy machine-wide behavior).
    /// </summary>
    public void SetCatalogAccountFolders(IReadOnlyList<CatalogDocument>? catalogDocuments)
    {
        SetAccountFolderDescriptors(catalogDocuments is null ? null : CatalogAccountReader.ReadAccountFolders(catalogDocuments));
    }

    public void SetAccountFolderDescriptors(IReadOnlyList<CatalogAccountDescriptor>? folders)
    {
        catalogAccountFolders = folders;
        OnPropertyChanged(nameof(HasCatalogAccountFilter));
        UpdateAccountSignOutVisibility();
        RecomputeValidation();
    }

    /// <summary>
    /// Reads the token-free snapshots of every discovered connector; only signed-in accounts become
    /// choices, so nothing connected shows the empty state instead of an unusable picker.
    /// When catalog folders were provided, choices are scoped to this catalog: folders already in
    /// the catalog appear (connected ones with live products, disconnected ones as sign-in
    /// required), and a catalog without folders shows the empty inline add form.
    /// </summary>
    public async Task RefreshAccountsAsync(CancellationToken cancellationToken = default)
    {
        await RefreshAvailableConnectorsAsync(cancellationToken);
        ApplyAccountSnapshots();
    }

    private void ApplyAccountSnapshots()
    {
        var liveAccounts = AvailableAccountConnectors
            .Where(item => item.Status is not null)
            .Select(item => (item.Session, Status: item.Status!))
            .ToArray();

        if (catalogAccountFolders is null)
        {
            ApplyAccountChoices(liveAccounts.Where(live => live.Status.IsConnected)
                .Select(live => new AddToListAccountChoice(live.Session, live.Status, AccountCatalogBuilder.BuildPlan(live.Status)))
                .ToArray());
            return;
        }

        var liveByProvider = liveAccounts
            .DistinctBy(live => live.Status.ProviderId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(live => live.Status.ProviderId, StringComparer.OrdinalIgnoreCase);
        var choices = new List<AddToListAccountChoice>();
        foreach (var folder in catalogAccountFolders)
        {
            if (liveByProvider.TryGetValue(folder.ProviderId, out var live) &&
                string.Equals(live.Status.AccountId, folder.AccountKey, StringComparison.OrdinalIgnoreCase) &&
                live.Status.IsConnected)
            {
                choices.Add(new AddToListAccountChoice(live.Session, live.Status, AccountCatalogBuilder.BuildPlan(live.Status)));
            }
            else
            {
                if (!liveByProvider.TryGetValue(folder.ProviderId, out var match))
                {
                    continue;
                }

                var disconnected = new AccountSessionStatus
                {
                    ProviderId = folder.ProviderId,
                    DisplayName = string.IsNullOrWhiteSpace(folder.DisplayName) ? folder.ProviderId : folder.DisplayName,
                    AccountId = folder.AccountKey,
                    AccountEmail = folder.AccountEmail,
                    IsConnected = false,
                    LastSyncedUtc = folder.LastSyncedUtc,
                    Products = [],
                };
                choices.Add(new AddToListAccountChoice(
                    match.Session, disconnected, AccountCatalogBuilder.BuildPlan(disconnected)));
            }
        }

        connectedAccountSources = liveByProvider.Values
            .Where(live => live.Status.IsConnected)
            .Select(live => new AddToListAccountChoice(live.Session, live.Status, AccountCatalogBuilder.BuildPlan(live.Status)))
            .ToArray();
        ApplyAccountChoices(choices);
    }

    private IReadOnlyList<AddToListAccountChoice> accountChoices = [];
    private IReadOnlyList<AddToListAccountChoice> connectedAccountSources = [];

    private void ApplyAccountChoices(IReadOnlyList<AddToListAccountChoice> choices)
    {
        accountChoices = choices;
        var session = IsSourceFromAccount ? selectedAccountSource?.Connector?.Session : null;
        var visibleChoices = choices.AsEnumerable();
        if (session is not null)
        {
            visibleChoices = visibleChoices.Concat(connectedAccountSources)
                .Where(choice => ReferenceEquals(choice.Session, session))
                .DistinctBy(choice => choice.Plan.FolderId, StringComparer.Ordinal);
        }

        var previousFolderId = SelectedAccount?.Plan.FolderId;
        AccountChoices.Clear();
        foreach (var choice in visibleChoices.OrderBy(choice => choice.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            AccountChoices.Add(choice);
        }

        SelectedAccount = AccountChoices.FirstOrDefault(choice => choice.Plan.FolderId == previousFolderId)
                          ?? AccountChoices.FirstOrDefault(choice => choice.Status.IsConnected)
                          ?? AccountChoices.FirstOrDefault();
        OnPropertyChanged(nameof(HasConnectedAccounts));
        OnPropertyChanged(nameof(ShowAccountEmptyState));
        OnPropertyChanged(nameof(ShowAccountPicker));
        OnPropertyChanged(nameof(SelectedAccountNeedsSignIn));
        UpdateAccountSignOutVisibility();
        RecomputeValidation();
    }

    private static IImage? ReadIcon(Func<object> read)
    {
        try
        {
            return read() as IImage;
        }
        catch (PluginIconResolutionException)
        {
            return null;
        }
    }

    private bool isAccountNetworkOnline = true;

    public void SetAccountNetworkOnline(bool isOnline)
    {
        isAccountNetworkOnline = isOnline;
        foreach (var connector in AvailableAccountConnectors)
        {
            connector.IsNetworkOnline = isOnline;
        }
    }

    public Func<Task<bool>>? PrepareCatalogSignInAsync { get; set; }

    /// <summary>Refreshes the inline account connectors (all discovered sessions).</summary>
    public async Task RefreshAvailableConnectorsAsync(CancellationToken cancellationToken = default)
    {
        foreach (var connector in AvailableAccountConnectors)
        {
            connector.StatusChanged -= OnConnectorStatusChanged;
        }

        AvailableAccountConnectors.Clear();
        foreach (var session in accountSessions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = new AccountConnectorItemViewModel(session)
            {
                IsNetworkOnline = isAccountNetworkOnline,
                PrepareCatalogSignInAsync = PrepareCatalogSignInAsync
            };
            item.StatusChanged += OnConnectorStatusChanged;
            AvailableAccountConnectors.Add(item);
            await item.RefreshAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }

        OnPropertyChanged(nameof(AvailableAccountConnectors));
        var previousSession = selectedAccountSource?.Connector?.Session;
        InternetSources = ProtocolSources.Concat(LiveInternetSources).Concat(AvailableAccountConnectors
            .OrderBy(connector => connector.ProviderName, StringComparer.CurrentCultureIgnoreCase)
            .Select(connector => new AddToListInternetSource(connector.ProviderName, Connector: connector,
                SourceIcon: ReadIcon(() => connector.Session.Icon))))
            .ToArray();
        selectedAccountSource = InternetSources.FirstOrDefault(source =>
            source.Connector is { } connector && ReferenceEquals(connector.Session, previousSession));
        OnPropertyChanged(nameof(InternetSources));
        OnPropertyChanged(nameof(InternetSourceGroups));
        OnPropertyChanged(nameof(HasInternetSources));
        OnPropertyChanged(nameof(SelectedInternetSource));
        OnPropertyChanged(nameof(VisibleAccountConnectors));
    }

    /// <summary>A connector signed in, synced or signed out, so the picker follows its new state.</summary>
    private void OnConnectorStatusChanged(object? sender, EventArgs e) => ApplyAccountSnapshots();

    private void UpdateAccountSignOutVisibility()
    {
        foreach (var connector in AvailableAccountConnectors.Where(item => item.ProviderId == "magix"))
        {
            var accountId = connector.Status?.AccountId;
            var linked = catalogAccountFolders?.FirstOrDefault(folder => folder.ProviderId == "magix" &&
                folder.FolderId == TargetParentId && folder.IsConnected && folder.HasFolderConnection &&
                string.Equals(folder.AccountKey, accountId, StringComparison.OrdinalIgnoreCase));
            connector.AllowSignOut = connector.ManagesRemoteCredentials && connector.Status?.IsConnected == true ||
                accountId is { Length: > 0 } &&
                    string.Equals(connector.AccountConnectedHere, accountId, StringComparison.OrdinalIgnoreCase);
            connector.DisconnectFolder = linked is null ? null : () =>
            {
                DisconnectAccountFolder?.Invoke(linked.FolderId);
                catalogAccountFolders = catalogAccountFolders?
                    .Select(folder => folder.FolderId == linked.FolderId
                        ? folder with { IsConnected = false, HasFolderConnection = false }
                        : folder).ToArray();
            };
        }
    }

    public ObservableCollection<DroppedSource> DroppedRoots { get; } = [];

    public bool HasMultipleDroppedRoots => DroppedRoots.Count > 1;

    [ObservableProperty] private DroppedSource? selectedDroppedRoot;

    /// <summary>Prefills the dialog from OS drag-and-drop sources; several roots stay pickable.</summary>
    public void ApplyDroppedSources(IReadOnlyList<DroppedSource> sources)
    {
        DroppedRoots.Clear();
        foreach (var source in sources)
        {
            DroppedRoots.Add(source);
        }

        OnPropertyChanged(nameof(HasMultipleDroppedRoots));

        SelectedDroppedRoot = null;
        if (DroppedRoots.Count > 0)
        {
            SelectedDroppedRoot = DroppedRoots[0];
        }
    }

    partial void OnSelectedDroppedRootChanged(DroppedSource? value)
    {
        if (value is not null)
        {
            ApplyDroppedSource(value);
        }
    }

    private void ApplyDroppedSource(DroppedSource source)
    {
        switch (source.Mode)
        {
            case AddToListSourceMode.Media when FindDrive(source.Value) is { } drive:
                SourceMode = AddToListSourceMode.Media;
                SelectedDrive = drive;
                MediaName = string.IsNullOrWhiteSpace(source.MediaName)
                    ? (string.IsNullOrWhiteSpace(drive.VolumeLabel) ? drive.DisplayName : drive.VolumeLabel)
                    : source.MediaName!;
                break;
            case AddToListSourceMode.Internet:
                if (SelectLiveInternetSourceForDrop(source.Value))
                {
                    break;
                }

                SourceMode = AddToListSourceMode.Internet;
                if (FillInternetFromUrl(source.Value) is not null &&
                    ToWebDavAddress(source.Value) is { } webDavAddress)
                {
                    // SkyCD reaches HTTP servers through WebDAV, the only HTTP transport it supports.
                    FillInternetFromUrl(webDavAddress);
                }

                break;
            default:
                SourceMode = AddToListSourceMode.Folder;
                SourceValue = source.Value;
                MediaName = source.MediaName ?? string.Empty;
                break;
        }
    }

    private bool SelectLiveInternetSourceForDrop(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var folderType = DropSourceResolver.InternetFolderType(uri);
        if (LiveInternetSources.FirstOrDefault(source =>
                string.Equals(source.FolderType, folderType, StringComparison.OrdinalIgnoreCase)) is not { } choice)
        {
            return false;
        }

        SelectedInternetSource = choice;
        MediaName = uri.Host;
        return true;
    }

    private static string? ToWebDavAddress(string address)
    {
        if (address.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return "webdavs://" + address[8..];
        }

        return address.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? "webdav://" + address[7..]
            : null;
    }

    private MediaDriveInfo? FindDrive(string path)
    {
        static string Trim(string value) => value.Trim().TrimEnd('/', '\\');

        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var candidate = Trim(path);
        return AvailableDrives.FirstOrDefault(drive =>
            string.Equals(candidate, Trim(drive.RootDirectory), comparison) ||
            string.Equals(candidate, Trim(drive.Name), comparison));
    }

    public void Dispose()
    {
        if (isDisposed)
        {
            return;
        }

        isDisposed = true;
        ReleaseCaptureSetup();
        ReleaseLiveInternetSetup();
        driveProvider.DrivesChanged -= OnDrivesChanged;
        InternetCredentials.ConfirmCommand.CanExecuteChanged -= OnInternetCredentialsChanged;
        InternetCredentials.PropertyChanged -= OnInternetCredentialPropertyChanged;
        CheckInternetConnectionCommand.Cancel();
        foreach (var connector in AvailableAccountConnectors)
        {
            connector.StatusChanged -= OnConnectorStatusChanged;
            connector.ConnectCommand.Cancel();
        }

        localizationSubscription.Dispose();
    }

    private void OnDrivesChanged(object? sender, EventArgs e)
    {
        RefreshDrives();
    }

    private static bool AreDrivesEqual(IReadOnlyList<MediaDriveInfo> first, IReadOnlyList<MediaDriveInfo> second)
    {
        if (first.Count != second.Count)
        {
            return false;
        }

        for (var i = 0; i < first.Count; i++)
        {
            if (first[i] != second[i])
            {
                return false;
            }
        }

        return true;
    }

    [RelayCommand(CanExecute = nameof(CanAttemptConfirm))]
    private async Task ConfirmAsync()
    {
        if (!CanAttemptConfirm)
        {
            return;
        }

        RefreshValidationMessages(FindValidationFailures());
        if (CanConfirm && (!IsSourceCapture || await PrepareCaptureSetupAsync()) &&
            (!IsLiveInternetSource || await AcceptLiveInternetSetupAsync()) && !isDisposed)
        {
            DialogAccepted = true;
        }
    }

    public void RestoreSourcePage(string? page)
    {
        SourceMode = page switch
        {
            nameof(AddToListSourceMode.Folder) => AddToListSourceMode.Folder,
            nameof(AddToListSourceMode.Internet) when HasInternetSources || IsLoadingAccounts =>
                PreferredInternetSourceMode(),
            nameof(AddToListSourceMode.TitleOnly) => AddToListSourceMode.TitleOnly,
            nameof(AddToListSourceMode.CaptureSource) when HasCaptureProviders => AddToListSourceMode.CaptureSource,
            _ => CanUseMedia ? AddToListSourceMode.Media : AddToListSourceMode.Folder,
        };
    }

    public void RestoreCaptureSource(string? providerId, string? kindId)
    {
        if (CaptureSourceOptions.FirstOrDefault(option => option.ProviderId == providerId &&
                (option.FolderType is null || option.FolderType == kindId)) is { } choice)
        {
            SelectedCaptureOption = choice;
            SelectedCaptureKind = CaptureKinds.FirstOrDefault(kind => kind.Id == kindId) ?? SelectedCaptureKind;
        }
    }

    [RelayCommand]
    private void SelectSource(string modeKey)
    {
        if (!Enum.TryParse<AddToListSourceMode>(modeKey, true, out var mode))
        {
            return;
        }

        if (mode == AddToListSourceMode.Media && !CanUseMedia)
        {
            return;
        }

        if (mode == AddToListSourceMode.CaptureSource && !HasCaptureProviders)
        {
            return;
        }

        if (mode == AddToListSourceMode.Internet && ProtocolSources.Count == 0)
        {
            if (InternetSources.FirstOrDefault() is { } first)
            {
                SelectedInternetSource = selectedLiveInternetSource ?? selectedAccountSource ?? first;
            }

            return;
        }

        SourceMode = mode == AddToListSourceMode.Internet ? PreferredInternetSourceMode() : mode;
    }

    [RelayCommand]
    private void SelectTarget(string targetKey)
    {
        if (Enum.TryParse<AddToListTargetPlacement>(targetKey, true, out var target) &&
            (target != AddToListTargetPlacement.SelectedFolder || CanTargetSelectedFolder))
        {
            TargetPlacement = target;
        }
    }

    partial void OnSelectedAccountChanged(AddToListAccountChoice? value)
    {
        OnPropertyChanged(nameof(ShowAccountNoProducts));
        OnPropertyChanged(nameof(SelectedAccountNeedsSignIn));
        RecomputeValidation();
    }

    partial void OnSelectedCaptureProviderChanged(ISourceFactoryPluginCapability? value)
    {
        if (value is not null && !ReferenceEquals(SelectedCaptureOption?.LegacyProvider, value))
        {
            SelectedCaptureOption = CaptureSourceOptions.FirstOrDefault(option => ReferenceEquals(option.LegacyProvider, value));
            return;
        }

        RefreshCaptureProvider(value);
    }

    private void RefreshCaptureProvider(ISourceFactoryPluginCapability? value)
    {
        ReleaseCaptureSetup();
        captureSetupOmitted = false;
        acceptedCaptureSettings = null;
        CaptureKinds.Clear();
        CaptureDevices.Clear();
        CaptureMessage = null;
        if (value is not null)
        {
            foreach (var kind in value.GetSourceKinds())
            {
                CaptureKinds.Add(kind);
            }
        }

        if (SelectedCaptureOption is { LiveSource: not null, FolderType: { } folderType } option)
        {
            CaptureKinds.Add(new SourceKind(folderType, option.DisplayName, string.Empty));
        }

        SelectedCaptureKind = CaptureKinds.FirstOrDefault();
        NotifyCaptureStateChanged();
        _ = LoadCaptureSetupAsync();
    }

    partial void OnSelectedCaptureKindChanged(SourceKind? value)
    {
        ReleaseCaptureSetup();
        captureSetupOmitted = false;
        acceptedCaptureSettings = null;
        RefreshCaptureKind();
        _ = LoadCaptureSetupAsync();
    }

    private void RefreshCaptureKind()
    {
        OnPropertyChanged(nameof(HasCaptureSetup));
        OnPropertyChanged(nameof(ShowLegacyCaptureFields));
        SetValidationMessage(ValidationTarget.CaptureLocation, null);
        CaptureDevices.Clear();
        CaptureLocation = string.Empty;
        CaptureMessage = null;
        if (!HasCaptureSetup && SelectedCaptureKind is { UseDevicePicker: true } kind && SelectedCaptureProvider is { } provider)
        {
            foreach (var device in provider.GetDevices(kind.Id))
            {
                CaptureDevices.Add(device);
            }

            if (CaptureDevices.Count == 0)
            {
                CaptureMessage = LocalizationService.Current.Get(UiKeys.CaptureNoDevices);
            }
        }

        SelectedCaptureDevice = CaptureDevices.FirstOrDefault();
        NotifyCaptureStateChanged();
    }

    partial void OnSelectedCaptureDeviceChanged(SourceDevice? value) => RecomputeValidation();

    partial void OnCaptureLocationChanged(string value) => RecomputeValidation();

    partial void OnCaptureDestinationChanged(string value) => RecomputeValidation();

    public void SelectCaptureDestination(string path, string folderName)
    {
        CaptureDestination = path;
        if (string.IsNullOrWhiteSpace(CaptureLabel) && !string.IsNullOrWhiteSpace(folderName))
        {
            CaptureLabel = folderName;
        }
    }

    private void NotifyCaptureStateChanged()
    {
        OnPropertyChanged(nameof(ShowCaptureDevicePicker));
        OnPropertyChanged(nameof(ShowCaptureFilePicker));
        OnPropertyChanged(nameof(ShowCaptureLocationField));
        OnPropertyChanged(nameof(CaptureLocationLabel));
        OnPropertyChanged(nameof(CaptureUrlExamples));
        OnPropertyChanged(nameof(HasCaptureUrlExamples));
        OnPropertyChanged(nameof(CaptureUrlDirectoryAttribution));
        RecomputeValidation();
    }

    /// <summary>The chosen location for the current kind: a device id, a file path or a stream URL.</summary>
    public string ResolveCaptureLocation() => HasCaptureSetup ? SelectedCaptureOption!.ProviderId : SelectedCaptureKind switch
    {
        { UseDevicePicker: true } => SelectedCaptureDevice?.Id ?? string.Empty,
        _ => CaptureLocation.Trim()
    };

    public SourceDraft CreateCaptureDraft() => new(
        SelectedCaptureKind?.Id ?? string.Empty,
        ResolveCaptureLocation(),
        CaptureDestination.Trim(),
        CatalogFolder: CaptureLabel.Trim(),
        CaptureLabel.Trim())
    {
        Settings = acceptedCaptureSettings ?? new Dictionary<string, string?>()
    };

    /// <summary>Captures one frame through the plugin so its detector overlay can be inspected inline.</summary>
    public async Task<SourcePreviewResult?> CapturePreviewAsync(CancellationToken cancellationToken = default)
    {
        if (HasCaptureSetup) return null;
        if (SelectedCaptureProvider is not { } provider || SelectedCaptureKind is not { } kind)
        {
            CaptureMessage = LocalizationService.Current.Get(UiKeys.CaptureUnavailable);
            return null;
        }

        IsCapturePreviewRunning = true;
        CaptureMessage = null;
        try
        {
            var result = await provider.CapturePreviewAsync(
                new SourceConfiguration(
                    string.Empty,
                    kind.Id,
                    ResolveCaptureLocation(),
                    CaptureDestination.Trim(),
                    CatalogFolder: string.Empty,
                    CaptureLabel),
                cancellationToken);
            if (!result.Succeeded)
            {
                CaptureMessage = result.Message ?? LocalizationService.Current.Get(UiKeys.CaptureUnavailable);
            }

            return result;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            CaptureMessage = exception.Message;
            return null;
        }
        finally
        {
            IsCapturePreviewRunning = false;
        }
    }

    public async Task StreamCapturePreviewAsync(Func<SourcePreviewResult, Task> publish,
        CancellationToken cancellationToken)
    {
        if (HasCaptureSetup) return;
        if (SelectedCaptureProvider is not ILiveCapturePreview preview)
        {
            if (await CapturePreviewAsync(cancellationToken) is { } result)
            {
                await publish(result);
            }

            return;
        }

        var draft = CreateCaptureDraft();
        if (string.IsNullOrWhiteSpace(draft.Location))
        {
            CaptureMessage = LocalizationService.Current.Get(TextKeys.CaptureSourceLocationRequired);
            return;
        }

        IsCapturePreviewRunning = true;
        CaptureMessage = null;
        try
        {
            await preview.StreamPreviewAsync(
                new SourceConfiguration(string.Empty, draft.KindId, draft.Location, draft.DestinationFolder,
                    draft.CatalogFolder, draft.Label), publish, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            CaptureMessage = exception.Message;
        }
        finally
        {
            IsCapturePreviewRunning = false;
        }
    }

    /// <summary>Persists the configured source through the selected plugin, which owns its capture loop.</summary>
    public async Task<SourceConfiguration> AddCaptureSourceAsync(CancellationToken cancellationToken = default)
    {
        if (GetCaptureValidationFailures().FirstOrDefault().Message is { } message)
        {
            throw new InvalidOperationException(message);
        }

        if (!await PrepareCaptureSetupAsync(cancellationToken))
            throw new OperationCanceledException(cancellationToken);
        var draft = CreateCaptureDraft();
        return SelectedCaptureProvider is ICaptureCatalogPlacement placement
            ? await placement.AddSourceAsync(draft, TargetParentId, cancellationToken)
            : await SelectedCaptureProvider!.AddSourceAsync(draft, cancellationToken);
    }

    partial void OnSourceModeChanged(AddToListSourceMode value)
    {
        if (value == AddToListSourceMode.CaptureSource)
            _ = LoadCaptureSetupAsync();
        else
        {
            ReleaseCaptureSetup();
            captureSetupOmitted = false;
            acceptedCaptureSettings = null;
        }
        RefreshLiveInternetSetup();
        ClearValidationMessages();
        CheckInternetConnectionCommand.NotifyCanExecuteChanged();

        if (value == AddToListSourceMode.FromAccount && CanTargetSelectedFolder)
        {
            // The account folder always lands under the chosen destination.
            TargetPlacement = AddToListTargetPlacement.SelectedFolder;
        }

        RecomputeValidation();
        OnPropertyChanged(nameof(IsSourceMedia));
        OnPropertyChanged(nameof(IsSourceFolder));
        OnPropertyChanged(nameof(IsSourceInternet));
        OnPropertyChanged(nameof(IsLiveInternetSource));
        OnPropertyChanged(nameof(IsInternetSourceSection));
        OnPropertyChanged(nameof(SelectedInternetSource));
        OnPropertyChanged(nameof(IsSourceTitleOnly));
        OnPropertyChanged(nameof(IsSourceFromAccount));
        OnPropertyChanged(nameof(IsSourceCapture));
        OnPropertyChanged(nameof(IsCaptureProviderPickerVisible));
        OnPropertyChanged(nameof(ShowCaptureDevicePicker));
        OnPropertyChanged(nameof(ShowCaptureFilePicker));
        OnPropertyChanged(nameof(ShowCaptureLocationField));
        OnPropertyChanged(nameof(IsNameEntryVisible));
        OnPropertyChanged(nameof(IsDestinationSectionVisible));
        OnPropertyChanged(nameof(ShowAccountEmptyState));
        OnPropertyChanged(nameof(ShowAccountPicker));
        OnPropertyChanged(nameof(IsLocationPickerVisible));
        OnPropertyChanged(nameof(IsScannedPathNoteVisible));
        OnPropertyChanged(nameof(CaptureUrlExamples));
        OnPropertyChanged(nameof(HasCaptureUrlExamples));
    }

    partial void OnSelectedDriveChanged(MediaDriveInfo? value)
    {
        if (value is not null && string.IsNullOrWhiteSpace(MediaName))
        {
            MediaName = !string.IsNullOrWhiteSpace(value.VolumeLabel)
                ? value.VolumeLabel
                : value.DisplayName;
        }

        RecomputeValidation();
    }

    partial void OnTargetPlacementChanged(AddToListTargetPlacement value)
    {
        if (IsLiveInternetSource)
        {
            RefreshLiveInternetSetup();
        }

        SetValidationMessage(ValidationTarget.MediaName, null);
        RecomputeValidation();
        OnPropertyChanged(nameof(IsTargetSelectedFolder));
        OnPropertyChanged(nameof(IsTargetNewMedia));
        OnPropertyChanged(nameof(TargetParentDescription));
        OnPropertyChanged(nameof(HasTargetParentDescription));
    }

    partial void OnMediaNameChanged(string value)
    {
        RecomputeValidation();
    }

    partial void OnSourceValueChanged(string value) => RecomputeValidation();

    public enum ValidationTarget
    {
        Catalog,
        MediaName,
        Drive,
        FolderPath,
        InternetAddress,
        InternetPort,
        InternetPath,
        InternetCredentials,
        Account,
        CaptureType,
        CaptureName,
        CaptureLocation,
        CaptureDestination,
    }

    private readonly Dictionary<ValidationTarget, string> validationMessages = [];

    /// <summary>Inline error under the media-name box (media, title only and "as new media").</summary>
    public string? MediaNameValidationMessage => MessageFor(ValidationTarget.MediaName);

    /// <summary>Inline error under the drive picker.</summary>
    public string? DriveValidationMessage => MessageFor(ValidationTarget.Drive);

    public string? FolderPathValidationMessage => MessageFor(ValidationTarget.FolderPath);

    public string? InternetAddressValidationMessage => MessageFor(ValidationTarget.InternetAddress);

    public string? InternetPortValidationMessage => MessageFor(ValidationTarget.InternetPort);

    /// <summary>Inline error under the share and folder path.</summary>
    public string? InternetPathValidationMessage => MessageFor(ValidationTarget.InternetPath);

    /// <summary>Inline error under the credentials form.</summary>
    public string? InternetCredentialsValidationMessage => MessageFor(ValidationTarget.InternetCredentials);

    /// <summary>Inline error under the account picker.</summary>
    public string? AccountValidationMessage => MessageFor(ValidationTarget.Account);

    /// <summary>Inline error under the capture source type picker.</summary>
    public string? CaptureTypeValidationMessage => MessageFor(ValidationTarget.CaptureType);

    public string? CaptureNameValidationMessage => MessageFor(ValidationTarget.CaptureName);

    /// <summary>Inline error under the capture location input.</summary>
    public string? CaptureLocationValidationMessage => MessageFor(ValidationTarget.CaptureLocation);

    /// <summary>Inline error under the capture destination input.</summary>
    public string? CaptureDestinationValidationMessage => MessageFor(ValidationTarget.CaptureDestination);

    private string? MessageFor(ValidationTarget target) => validationMessages.GetValueOrDefault(target);

    public void ValidateField(ValidationTarget target) =>
        SetValidationMessage(target, FindValidationFailures().FirstOrDefault(failure => failure.Target == target).Message);

    private void SetValidationMessage(ValidationTarget target, string? message)
    {
        if (MessageFor(target) == message)
        {
            return;
        }

        if (message is null)
        {
            validationMessages.Remove(target);
        }
        else
        {
            validationMessages[target] = message;
        }

        OnPropertyChanged(target + "ValidationMessage");
    }

    private void ClearValidationMessages()
    {
        foreach (var target in validationMessages.Keys.ToArray())
        {
            SetValidationMessage(target, null);
        }
    }

    private void RefreshValidationMessages(IEnumerable<(ValidationTarget Target, string Message)> failures,
        IEnumerable<ValidationTarget>? fields = null)
    {
        var messages = failures.ToDictionary(failure => failure.Target, failure => failure.Message);
        foreach (var target in fields ?? Enum.GetValues<ValidationTarget>())
        {
            SetValidationMessage(target, messages.GetValueOrDefault(target));
        }
    }

    private void RecomputeValidation()
    {
        ValidationMessage = FindValidationFailures().FirstOrDefault().Message;
        OnPropertyChanged(nameof(CanConfirm));
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    private IEnumerable<(ValidationTarget Target, string Message)> FindValidationFailures()
    {
        if (IsCatalogLocked)
        {
            yield return (ValidationTarget.Catalog, LocalizationService.Current.Get(UiKeys.CatalogPasswordLocked));
            yield break;
        }


        if (IsLiveInternetSource && string.IsNullOrWhiteSpace(MediaName) ||
            !IsSourceCapture && !IsMagixSource && TargetPlacement == AddToListTargetPlacement.NewMedia &&
            string.IsNullOrWhiteSpace(MediaName))
        {
            yield return (ValidationTarget.MediaName,
                LocalizationService.Current.Get(TextKeys.MediaNameIsRequiredWhenAddingAsNewMedia));
        }
        else if (IsSourceMedia && string.IsNullOrWhiteSpace(MediaName))
        {
            yield return (ValidationTarget.MediaName,
                LocalizationService.Current.Get(TextKeys.MediaNameIsRequiredForMediaSource));
        }
        else if (IsSourceTitleOnly && string.IsNullOrWhiteSpace(MediaName))
        {
            yield return (ValidationTarget.MediaName,
                LocalizationService.Current.Get(TextKeys.MediaNameIsRequiredForTitleOnly));
        }

        switch (SourceMode)
        {
            case AddToListSourceMode.Media when SelectedDrive is null && AvailableDrives.Count > 0:
                yield return (ValidationTarget.Drive, LocalizationService.Current.Get(TextKeys.DriveMustBeSelected));
                break;
            case AddToListSourceMode.Folder when string.IsNullOrWhiteSpace(SourceValue):
                yield return (ValidationTarget.FolderPath,
                    LocalizationService.Current.Get(TextKeys.FolderPathIsRequiredForFolderSource));
                break;
            case AddToListSourceMode.Internet:
                foreach (var failure in GetInternetValidationFailures())
                {
                    yield return failure;
                }
                break;
            case AddToListSourceMode.FromAccount when SelectedAccount is null && HasConnectedAccounts:
                yield return (ValidationTarget.Account, LocalizationService.Current.Get(UiKeys.AccountSelectPrompt));
                break;
            case AddToListSourceMode.FromAccount when SelectedAccount is { Status.IsConnected: false }:
                yield return (ValidationTarget.Account, LocalizationService.Current.Get(UiKeys.AccountNotSignedIn));
                break;
            case AddToListSourceMode.CaptureSource:
                foreach (var failure in GetCaptureValidationFailures())
                {
                    yield return failure;
                }
                break;
        }
    }

    private IEnumerable<(ValidationTarget Target, string Message)> GetCaptureValidationFailures()
    {
        if (!HasCaptureSetup && string.IsNullOrWhiteSpace(CaptureLabel))
        {
            yield return (ValidationTarget.CaptureName, LocalizationService.Current.Get(UiKeys.CaptureNameRequired));
        }

        if (SelectedCaptureOption is null)
        {
            yield return (ValidationTarget.CaptureType, LocalizationService.Current.Get(UiKeys.CaptureUnavailable));
        }
        else if (SelectedCaptureKind is null)
        {
            yield return (ValidationTarget.CaptureType, LocalizationService.Current.Get(TextKeys.CaptureSourceTypeRequired));
        }

        var destination = CaptureDestination.Trim();
        if (string.IsNullOrWhiteSpace(destination))
        {
            yield return (ValidationTarget.CaptureDestination,
                LocalizationService.Current.Get(TextKeys.CaptureDestinationIsRequired));
        }
        else if (!Path.IsPathFullyQualified(destination))
        {
            yield return (ValidationTarget.CaptureDestination,
                LocalizationService.Current.Get(TextKeys.CaptureDestinationNotAbsolute));
        }

        if (HasCaptureSetup || SelectedCaptureKind is not { } kind)
        {
            yield break;
        }

        var location = ResolveCaptureLocation();
        if (string.IsNullOrWhiteSpace(location))
        {
            yield return (ValidationTarget.CaptureLocation,
                LocalizationService.Current.Get(TextKeys.CaptureSourceLocationRequired));
        }
        else if (!kind.UseDevicePicker && !kind.UseFilePicker &&
            !Uri.TryCreate(location, UriKind.Absolute, out _))
        {
            yield return (ValidationTarget.CaptureLocation,
                LocalizationService.Current.Get(TextKeys.CaptureSourceUrlInvalid));
        }
    }
}
