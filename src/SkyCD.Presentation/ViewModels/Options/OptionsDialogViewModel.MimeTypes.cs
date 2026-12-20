using SkyCD.Core.Media;
using SkyCD.Presentation.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Presentation.MediaCache;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class OptionsDialogViewModel
{
    private const string MimeTypesCategoryId = "mime-types";
    private MimeTypeRegistry? mimeTypeRegistry;
    private readonly Dictionary<string, string[]> mimeTypeOverrides = new(StringComparer.OrdinalIgnoreCase);
    private Func<string, string, Task<bool>>? confirmMimeCatalogUpdate;
    private Func<string, string, Task>? mimeCatalogScheduled;
    private Func<Task>? scheduleMimeCatalogUpdate;

    [ObservableProperty] private string mimeTypeFilter = string.Empty;
    [ObservableProperty] private MimeTypeOptionRow? selectedMimeType;
    [ObservableProperty] private bool isAddingMimeType;
    [ObservableProperty] private string newMimeType = string.Empty;
    [ObservableProperty] private string newMimeExtensions = string.Empty;
    [ObservableProperty] private string? mimeTypeValidationMessage;
    [ObservableProperty] private string? mimeExtensionsValidationMessage;

    public void ValidateMimeType() => SetMimeTypeValidation(MimeTypeRegistry.NormalizeMimeType(NewMimeType));

    public void ValidateMimeExtensions() => SetMimeExtensionsValidation(ReadMimeExtensions());

    private void SetMimeTypeValidation(string? type) =>
        MimeTypeValidationMessage = type is null ? LocalizationService.Current.Get(AppUiKeys.InvalidMimeType) : null;

    private void SetMimeExtensionsValidation(string?[] extensions) =>
        MimeExtensionsValidationMessage = extensions.Length == 0 || extensions.Any(extension => extension is null)
            ? LocalizationService.Current.Get(AppUiKeys.InvalidMimeExtensions)
            : null;

    private string?[] ReadMimeExtensions() =>
        NewMimeExtensions.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(MimeTypeRegistry.NormalizeExtension).ToArray();

    private void ClearMimeValidation()
    {
        MimeTypeValidationMessage = null;
        MimeExtensionsValidationMessage = null;
    }

    public bool ShowMimeTypesSection => CurrentCategory.Id == MimeTypesCategoryId && IsCurrentCategoryVisibleInSearch;

    public IReadOnlyList<MimeTypeOptionRow> FilteredMimeTypes
    {
        get
        {
            var query = MimeTypeFilter.Trim();
            return (mimeTypeRegistry?.GetMimeTypes(mimeTypeOverrides).AsEnumerable() ?? [])
                .Where(item => item.Value.Length > 0)
                .Where(item => item.Key.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    item.Value.Any(extension => extension.Contains(query, StringComparison.OrdinalIgnoreCase)))
                .Select(item => new MimeTypeOptionRow(item.Key, string.Join(", ", item.Value)))
                .ToArray();
        }
    }

    public void SetMimeCatalogUpdate(Func<string, string, Task<bool>> confirm, Func<string, string, Task> scheduled,
        Func<Task> schedule)
    {
        confirmMimeCatalogUpdate = confirm;
        mimeCatalogScheduled = scheduled;
        scheduleMimeCatalogUpdate = schedule;
    }

    public void IncludeMimeTypes(IEnumerable<MimeTypeMappingDocument> additions)
    {
        var changed = false;
        foreach (var (name, extensions) in MimeTypeRegistry.ReadOverrides(additions))
        {
            if (extensions.Length == 0 || mimeTypeOverrides.ContainsKey(name))
            {
                continue;
            }

            mimeTypeOverrides[name] = extensions;
            changed = true;
        }

        if (changed)
        {
            OnPropertyChanged(nameof(FilteredMimeTypes));
        }
    }

    public void SetMimeTypes(MimeTypeRegistry registry, IEnumerable<MimeTypeMappingDocument>? saved = null)
    {
        var wasAvailable = mimeTypeRegistry is not null;
        mimeTypeRegistry = registry;
        if (saved is not null)
        {
            mimeTypeOverrides.Clear();
            foreach (var (name, extensions) in MimeTypeRegistry.ReadOverrides(saved)) mimeTypeOverrides[name] = extensions;
        }
        if (!wasAvailable)
        {
            RefreshCategoriesPreservingSelection();
        }

        OnPropertyChanged(nameof(FilteredMimeTypes));
    }

    public List<MimeTypeMappingDocument> GetMimeTypeOverrides() => mimeTypeOverrides
        .Select(entry => new MimeTypeMappingDocument { MimeType = entry.Key, Extensions = entry.Value.ToList() }).ToList();

    partial void OnMimeTypeFilterChanged(string value) => OnPropertyChanged(nameof(FilteredMimeTypes));
    partial void OnSelectedMimeTypeChanged(MimeTypeOptionRow? value) => RemoveMimeMappingCommand.NotifyCanExecuteChanged();

    [RelayCommand]
    private void BeginAddMimeMapping()
    {
        NewMimeType = string.Empty;
        NewMimeExtensions = string.Empty;
        ClearMimeValidation();
        IsAddingMimeType = true;
    }

    [RelayCommand]
    private void ApplyMimeMapping()
    {
        var name = MimeTypeRegistry.NormalizeMimeType(NewMimeType);
        var extensions = ReadMimeExtensions();
        SetMimeTypeValidation(name);
        SetMimeExtensionsValidation(extensions);
        if (name is null || MimeExtensionsValidationMessage is not null)
        {
            return;
        }

        mimeTypeOverrides[name] = extensions.OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        CancelMimeMapping();
        OnPropertyChanged(nameof(FilteredMimeTypes));
        SelectedMimeType = FilteredMimeTypes.FirstOrDefault(row => row.MimeType == name);
    }

    [RelayCommand]
    private void CancelMimeMapping()
    {
        IsAddingMimeType = false;
        ClearMimeValidation();
    }

    private bool CanRemoveMimeMapping(MimeTypeOptionRow? row) => (row ?? SelectedMimeType) is not null;

    [RelayCommand(CanExecute = nameof(CanRemoveMimeMapping))]
    private async Task RemoveMimeMappingAsync(MimeTypeOptionRow? row)
    {
        if ((row ?? SelectedMimeType) is not { } selected) return;
        if (!await ConfirmRemoveAsync(LocalizationService.Current.Format(
                TextKeys.RemoveMimeMappingConfirm, selected.MimeType)))
        {
            return;
        }

        mimeTypeOverrides[selected.MimeType] = [];
        SelectedMimeType = null;
        OnPropertyChanged(nameof(FilteredMimeTypes));
    }

    [RelayCommand]
    private async Task UpdateMimeCatalogAsync()
    {
        if (scheduleMimeCatalogUpdate is null || confirmMimeCatalogUpdate is null || mimeCatalogScheduled is null)
        {
            return;
        }

        var title = LocalizationService.Current.Get(AppUiKeys.UpdateMimeTypes);
        if (!await confirmMimeCatalogUpdate(title, LocalizationService.Current.Get(AppUiKeys.UpdateMimeTypesConfirm)))
        {
            return;
        }

        await mimeCatalogScheduled(title, LocalizationService.Current.Get(AppUiKeys.UpdateMimeTypesScheduled));
        await scheduleMimeCatalogUpdate();
    }

    [RelayCommand]
    private void ResetMimeMappings()
    {
        mimeTypeOverrides.Clear();
        SelectedMimeType = null;
        CancelMimeMapping();
        OnPropertyChanged(nameof(FilteredMimeTypes));
    }
}
