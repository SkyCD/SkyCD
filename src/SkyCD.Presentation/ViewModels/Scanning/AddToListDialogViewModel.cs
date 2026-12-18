using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using SkyCD.Presentation.Localization;
using Avalonia.Controls;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.Documents;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities;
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
    private readonly IDisposable localizationSubscription;
    private bool isDisposed;

    public AddToListDialogViewModel(
        IMediaDriveProvider? driveProvider = null,
        AddToListSourceMode initialSourceMode = AddToListSourceMode.Media,
        IReadOnlyList<LocationItemViewModel>? locationOptions = null,
        bool deferDriveEnumeration = false,
        IReadOnlyList<MediaDriveInfo>? initialDrives = null,
        IReadOnlyList<AddToListInternetSource>? liveInternetSources = null,
        IReadOnlyList<AddToListCaptureSource>? liveCaptureSources = null)
    {
        this.driveProvider = driveProvider ?? new SystemMediaDriveProvider();
        InternetSources = liveInternetSources ?? [];
        IsLoadingDrives = deferDriveEnumeration && initialDrives is null;
        if (!deferDriveEnumeration)
        {
            this.driveProvider.DrivesChanged += OnDrivesChanged;
        }
        SetLocationChoices(locationOptions ?? []);

        CaptureSourceOptions = liveCaptureSources ?? [];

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

        RecomputeValidation();
        localizationSubscription = LocalizationObserver.Observe(this, static vm =>
        {
            vm.RecomputeValidation();
            vm.RefreshValidationMessages(vm.FindValidationFailures(), vm.validationMessages.Keys.ToArray());
            vm.RefreshLocationChoiceLabels();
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
        LocationChoices[0].Name = LocalizationService.Current.Get(AppUiKeys.LocationNone);
    }

    [ObservableProperty] private MediaDriveInfo? selectedDrive;

    [ObservableProperty] private bool isCatalogLocked;

    partial void OnIsCatalogLockedChanged(bool value) => RecomputeValidation();

    public bool CanConfirm =>
        CanAttemptConfirm &&
        string.IsNullOrWhiteSpace(ValidationMessage);

    private bool CanAttemptConfirm =>
        !IsCatalogLocked &&
        (!IsSourceMedia || !IsLoadingDrives) &&
        (!IsTargetSelectedFolder || CanTargetSelectedFolder) &&
        (!IsSourceInternet || SelectedInternetSource is not null);

    partial void OnIsLoadingDrivesChanged(bool value) => ConfirmCommand.NotifyCanExecuteChanged();

    public bool IsSourceMedia => SourceMode == AddToListSourceMode.Media;

    public bool IsSourceFolder => SourceMode == AddToListSourceMode.Folder;


    public bool IsSourceInternet => SourceMode == AddToListSourceMode.Internet;

    public bool IsSourceTitleOnly => SourceMode == AddToListSourceMode.TitleOnly;


    public bool IsSourceCapture => SourceMode == AddToListSourceMode.CaptureSource;

    /// <summary>Plugin-provided capture source types; the button only appears while at least one is enabled.</summary>
    public IReadOnlyList<AddToListCaptureSource> CaptureSourceOptions { get; }

    [ObservableProperty] private AddToListCaptureSource? selectedCaptureOption;

    partial void OnSelectedCaptureOptionChanged(AddToListCaptureSource? value)
    {
        ReleaseCaptureSetup();
        captureSetupOmitted = false;
        acceptedCaptureSettings = null;
        CaptureMessage = null;
        OnPropertyChanged(nameof(HasCaptureSetup));
        RecomputeValidation();
        _ = LoadCaptureSetupAsync();
    }

    [ObservableProperty] private string captureDestination = string.Empty;

    [ObservableProperty] private string captureLabel = string.Empty;

    partial void OnCaptureLabelChanged(string value) => RecomputeValidation();

    /// <summary>Inline feedback for device enumeration and preview failures, never a modal dialog.</summary>
    [ObservableProperty] private string? captureMessage;

    public string? CatalogPath { get; set; }
    internal string CaptureSourceDisplayName => SelectedCaptureOption?.DisplayName ?? string.Empty;

    internal IReadOnlyDictionary<string, string?> CaptureSettings => acceptedCaptureSettings
        ?? new Dictionary<string, string?>();

    internal bool CaptureSettingsNeedPassword => SelectedCaptureOption?.LiveSource is IHasSecretProperties source &&
        acceptedCaptureSettings?.Any(setting => setting.Value is not null &&
            source.SecretPropertiesNames.Contains($"{KnownPropertyKeys.LiveSourceConfiguration}.{setting.Key}", StringComparer.OrdinalIgnoreCase)) == true;

    public bool HasCaptureSetup => SelectedCaptureOption is not null;
    [ObservableProperty] private object? captureSetupContent;
    private PluginConfigurationPage? captureSetupPage;
    private bool captureSetupOmitted;
    private CancellationTokenSource? captureSetupCancellation;
    private Task? captureSetupTask;
    private IReadOnlyDictionary<string, string?>? acceptedCaptureSettings;

    public Task LoadCaptureSetupAsync()
    {
        if (isDisposed || !IsSourceCapture || SelectedCaptureOption is not { } option)
            return Task.CompletedTask;
        if (captureSetupTask is not null) return captureSetupTask;
        var cancellation = new CancellationTokenSource();
        captureSetupCancellation = cancellation;
        captureSetupTask = LoadCaptureSetupCoreAsync(option.LiveSource, option.FolderType, option.DisplayName, cancellation.Token);
        return captureSetupTask;
    }

    private async Task LoadCaptureSetupCoreAsync(ILiveSource source, string folderType, string displayName, CancellationToken token)
    {
        PluginConfigurationPage? created = null;
        try
        {
            var parentId = CanTargetSelectedFolder
                ? TargetParentId
                : null;
            created = await source.GetFormFieldsForCreateAsync(folderType, CatalogPath, parentId, token);
            if (token.IsCancellationRequested || isDisposed) return;
            if (created is null)
            {
                captureSetupOmitted = true;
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
        if (!HasCaptureSetup) return false;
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

    /// <summary>Capture sources use their own name field.</summary>
    public bool IsNameEntryVisible => !IsSourceCapture;

    public bool IsDestinationSectionVisible => !IsSourceCapture;

    public bool CanUseMedia => IsLoadingDrives || AvailableDrives.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseMedia))]
    private bool isLoadingDrives;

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
        : LocalizationService.Current.Format(AppUiKeys.DropTargetFormat, TargetParentName);

    public bool HasTargetParentDescription =>
        IsTargetSelectedFolder && !string.IsNullOrWhiteSpace(TargetParentDescription);

    public void SetTargetParent(string? parentId, string? displayName, bool canAdd = true)
    {
        TargetParentId = string.IsNullOrWhiteSpace(parentId) ? null : parentId;
        TargetParentName = displayName;
        CanTargetSelectedFolder = canAdd;
        OnPropertyChanged(nameof(CanTargetSelectedFolder));
        if (!canAdd)
        {
            TargetPlacement = AddToListTargetPlacement.NewMedia;
        }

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

    public Func<Task<bool>>? PrepareCatalogSignInAsync { get; set; }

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
                SelectLiveInternetSourceForDrop(source.Value);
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
        if (InternetSources.FirstOrDefault(source =>
                string.Equals(source.FolderType, folderType, StringComparison.OrdinalIgnoreCase)) is not { } choice)
        {
            return false;
        }

        SelectedInternetSource = choice;
        MediaName = uri.Host;
        return true;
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
            (!IsSourceInternet || await AcceptLiveInternetSetupAsync()) && !isDisposed)
        {
            DialogAccepted = true;
        }
    }

    public void RestoreSourcePage(string? page)
    {
        SourceMode = page switch
        {
            nameof(AddToListSourceMode.Folder) => AddToListSourceMode.Folder,
            nameof(AddToListSourceMode.Internet) when HasInternetSources => AddToListSourceMode.Internet,
            nameof(AddToListSourceMode.TitleOnly) => AddToListSourceMode.TitleOnly,
            nameof(AddToListSourceMode.CaptureSource) when HasCaptureProviders => AddToListSourceMode.CaptureSource,
            _ => CanUseMedia ? AddToListSourceMode.Media : AddToListSourceMode.Folder,
        };
    }

    public void RestoreCaptureSource(string? providerId, string? kindId)
    {
        if (CaptureSourceOptions.FirstOrDefault(option => option.ProviderId == providerId &&
                option.FolderType == kindId) is { } choice)
        {
            SelectedCaptureOption = choice;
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

        if (mode != AddToListSourceMode.Internet || HasInternetSources)
        {
            SourceMode = mode;
        }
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

    partial void OnCaptureDestinationChanged(string value) => RecomputeValidation();

    public void SelectCaptureDestination(string path, string folderName)
    {
        CaptureDestination = path;
        if (string.IsNullOrWhiteSpace(CaptureLabel) && !string.IsNullOrWhiteSpace(folderName))
        {
            CaptureLabel = folderName;
        }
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
        if (value == AddToListSourceMode.Internet)
        {
            selectedLiveInternetSource ??= InternetSources.FirstOrDefault();
        }
        RefreshLiveInternetSetup();
        ClearValidationMessages();

        RecomputeValidation();
        OnPropertyChanged(nameof(IsSourceMedia));
        OnPropertyChanged(nameof(IsSourceFolder));
        OnPropertyChanged(nameof(IsSourceInternet));
        OnPropertyChanged(nameof(SelectedInternetSource));
        OnPropertyChanged(nameof(IsSourceTitleOnly));
        OnPropertyChanged(nameof(IsSourceCapture));
        OnPropertyChanged(nameof(IsCaptureProviderPickerVisible));
        OnPropertyChanged(nameof(IsNameEntryVisible));
        OnPropertyChanged(nameof(IsDestinationSectionVisible));
        OnPropertyChanged(nameof(IsLocationPickerVisible));
        OnPropertyChanged(nameof(IsScannedPathNoteVisible));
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
        if (IsSourceInternet)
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
        CaptureDestination,
    }

    private readonly Dictionary<ValidationTarget, string> validationMessages = [];

    /// <summary>Inline error under the media-name box (media, title only and "as new media").</summary>
    public string? MediaNameValidationMessage => MessageFor(ValidationTarget.MediaName);

    /// <summary>Inline error under the drive picker.</summary>
    public string? DriveValidationMessage => MessageFor(ValidationTarget.Drive);

    public string? FolderPathValidationMessage => MessageFor(ValidationTarget.FolderPath);

    /// <summary>Inline error under the account picker.</summary>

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
            yield return (ValidationTarget.Catalog, LocalizationService.Current.Get(AppUiKeys.CatalogPasswordLocked));
            yield break;
        }


        if (IsSourceInternet && string.IsNullOrWhiteSpace(MediaName) ||
            !IsSourceCapture && TargetPlacement == AddToListTargetPlacement.NewMedia &&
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

    }
}
