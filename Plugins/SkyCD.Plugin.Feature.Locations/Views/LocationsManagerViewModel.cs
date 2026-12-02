using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.SDK.Capabilities.Catalog.Locations;
using SkyCD.SDK.Plugins;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.UI.Localization;
using SkyCD.UI.Configuration;

namespace SkyCD.Plugin.Feature.Locations.Views;

/// <summary>
/// Edits locations through the API supplied by the owning view.
/// </summary>
public sealed partial class LocationsManagerViewModel : ObservableObject
{
    private readonly ILocationApi api;
    private readonly Action? onChanged;

    public LocationsManagerViewModel(ILocationApi api, Action? onChanged = null)
    {
        this.api = api ?? throw new ArgumentNullException(nameof(api));
        this.onChanged = onChanged;
        Reload();
    }

    public ObservableCollection<LocationRow> Locations { get; } = [];

    [ObservableProperty] private LocationRow? selectedLocation;
    [ObservableProperty] private string statusText = string.Empty;
    [ObservableProperty] private string errorText = string.Empty;
    [ObservableProperty] private bool isCatalogOpen;

    public bool ShowCatalogUnavailable => !IsCatalogOpen;

    public bool HasStatus => !string.IsNullOrEmpty(StatusText);

    public bool HasError => !string.IsNullOrEmpty(ErrorText);

    /// <summary>Raised when the merge action runs; the view answers by showing the destination picker.</summary>
    public event EventHandler? MergeLocationsRequested;
    internal event Action<LocationRow?>? LocationEditorRequested;

    partial void OnIsCatalogOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowCatalogUnavailable));
        NotifyCommands();
    }

    partial void OnStatusTextChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    partial void OnErrorTextChanged(string value) => OnPropertyChanged(nameof(HasError));

    partial void OnSelectedLocationChanged(LocationRow? value) => NotifyCommands();

    [RelayCommand(CanExecute = nameof(CanAddLocation))]
    private void AddLocation() => LocationEditorRequested?.Invoke(null);

    private bool CanAddLocation() => IsCatalogOpen;

    [RelayCommand(CanExecute = nameof(CanDeleteLocation))]
    private void EditLocation() => LocationEditorRequested?.Invoke(SelectedLocation);

    [RelayCommand(CanExecute = nameof(CanDeleteLocation))]
    private void DeleteLocation()
    {
        ErrorText = string.Empty;
        if (SelectedLocation is not { } selected)
        {
            return;
        }

        var usageCount = selected.UsageCount;
        try
        {
            api.DeleteLocation(selected.Id);
            Reload();
            StatusText = usageCount > 0
                ? LocalizationService.Current.Format(LocationsKeys.LocationDeletedInUse, selected.Name, usageCount)
                : LocalizationService.Current.Format(LocationsKeys.LocationDeleted, selected.Name);
            onChanged?.Invoke();
        }
        catch (LocationApiException exception)
        {
            ErrorText = Describe(exception);
        }
    }

    private bool CanDeleteLocation() => SelectedLocation is not null;

    [RelayCommand(CanExecute = nameof(CanMergeLocations))]
    private void MergeLocations() => MergeLocationsRequested?.Invoke(this, EventArgs.Empty);

    private bool CanMergeLocations() => SelectedLocation is not null && Locations.Count > 1;

    internal LocationGeography? GetGeography(LocationRow? row) =>
        row is null ? null : (api as ILocationGeographyApi)?.GetGeography(row.Id);

    internal string? SaveLocation(LocationRow? row, string name, LocationGeography? geography)
    {
        ErrorText = string.Empty;
        var geographyApi = api as ILocationGeographyApi;
        try
        {
            if (geographyApi is null && geography is not null)
            {
                throw new LocationApiCatalogUnavailableException();
            }

            var previous = GetGeography(row);
            string id = string.Empty;
            void Save()
            {
                if (row is null)
                {
                    id = api.CreateLocation(name).Id;
                }
                else
                {
                    id = row.Id;
                    api.RenameLocation(id, name);
                }

                if (geography != previous)
                {
                    geographyApi?.SetGeography(id, geography);
                }
            }

            if (api is ILocationEditBatch batch)
            {
                batch.CaptureLocationEditBatch()(Save);
            }
            else
            {
                Save();
            }

            Reload(id);
            StatusText = LocalizationService.Current.Format(
                row is null ? LocationsKeys.LocationCreated : LocationsKeys.LocationUpdated, name.Trim());
            onChanged?.Invoke();
            return null;
        }
        catch (LocationApiException exception)
        {
            return Describe(exception);
        }
    }

    /// <summary>Rows the merge dialog may offer as a destination.</summary>
    public IReadOnlyList<LocationRow> GetMergeDestinations(LocationRow source) =>
        Locations.Where(location => !string.Equals(location.Id, source.Id, StringComparison.Ordinal)).ToArray();

    /// <summary>Merges the source into the destination chosen in the merge dialog.</summary>
    public void ConfirmMergeLocations(LocationRow source, LocationRow target)
    {
        ErrorText = string.Empty;
        if (string.Equals(source.Id, target.Id, StringComparison.Ordinal) ||
            !Locations.Contains(source) ||
            !Locations.Contains(target))
        {
            return;
        }

        try
        {
            api.MergeLocations(source.Id, target.Id);
            Reload(target.Id);
            StatusText = LocalizationService.Current.Format(LocationsKeys.LocationMerged, source.Name, target.Name);
            onChanged?.Invoke();
        }
        catch (LocationApiException exception)
        {
            ErrorText = Describe(exception);
        }
    }

    internal string? ApplyPreparedLocationEdits(Action apply)
    {
        try
        {
            apply();
            ErrorText = string.Empty;
            return null;
        }
        catch (LocationApiException exception)
        {
            ErrorText = Describe(exception);
            return ErrorText;
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(GetType(), "configure", exception);
            ErrorText = LocalizationService.Current.Get(LocationsKeys.LocationSaveFailed);
            return ErrorText;
        }
    }

    private void Reload(string? selectId = null)
    {
        IsCatalogOpen = api.IsCatalogOpen;
        selectId ??= SelectedLocation?.Id;
        Locations.Clear();
        if (IsCatalogOpen)
        {
            foreach (var location in api.GetLocations())
            {
                Locations.Add(new LocationRow(location.Id, location.Name, location.UsageCount));
            }
        }

        SelectedLocation = Locations.FirstOrDefault(location => location.Id == selectId) ?? Locations.FirstOrDefault();
        NotifyCommands();
    }

    private void NotifyCommands()
    {
        AddLocationCommand.NotifyCanExecuteChanged();
        EditLocationCommand.NotifyCanExecuteChanged();
        DeleteLocationCommand.NotifyCanExecuteChanged();
        MergeLocationsCommand.NotifyCanExecuteChanged();
    }

    private static string Describe(LocationApiException exception) => exception switch
    {
        LocationApiNameRequiredException => LocalizationService.Current.Get(LocationsKeys.LocationNameRequired),
        LocationApiDuplicateNameException duplicate =>
            LocalizationService.Current.Format(LocationsKeys.LocationNameDuplicate, duplicate.Name),
        LocationApiCatalogUnavailableException => LocalizationService.Current.Get(LocationsKeys.CatalogUnavailable),
        LocationApiNotFoundException or LocationApiEntryNotFoundException =>
            LocalizationService.Current.Get(LocationsKeys.LocationNotFound),
        _ => exception.Message
    };
}
