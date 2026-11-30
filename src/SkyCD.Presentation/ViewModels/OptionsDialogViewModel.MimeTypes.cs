using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Presentation.ViewModels;

public partial class OptionsDialogViewModel
{
    private const string MimeTypesCategoryId = "mime-types";
    private IMimeTypeRegistry? mimeTypeRegistry;

    [ObservableProperty] private string mimeTypeFilter = string.Empty;
    [ObservableProperty] private bool includeMimeTypesWithoutExtensions;

    public bool ShowMimeTypesSection => CurrentCategory.Id == MimeTypesCategoryId && IsCurrentCategoryVisibleInSearch;

    public IReadOnlyList<MimeTypeOptionRow> FilteredMimeTypes
    {
        get
        {
            var query = MimeTypeFilter.Trim();
            return (mimeTypeRegistry?.GetMimeTypes() ?? [])
                .Where(item => IncludeMimeTypesWithoutExtensions || item.Extensions.Count > 0)
                .Where(item => item.MimeType.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    item.Extensions.Any(extension => extension.Contains(query, StringComparison.OrdinalIgnoreCase)))
                .Select(item => new MimeTypeOptionRow(item.MimeType, string.Join(", ", item.Extensions)))
                .ToArray();
        }
    }

    public void SetMimeTypes(IMimeTypeRegistry registry)
    {
        var wasAvailable = mimeTypeRegistry is not null;
        mimeTypeRegistry = registry;
        if (!wasAvailable)
        {
            RefreshCategoriesPreservingSelection();
        }

        OnPropertyChanged(nameof(FilteredMimeTypes));
    }

    partial void OnMimeTypeFilterChanged(string value) => OnPropertyChanged(nameof(FilteredMimeTypes));
    partial void OnIncludeMimeTypesWithoutExtensionsChanged(bool value) => OnPropertyChanged(nameof(FilteredMimeTypes));
}
