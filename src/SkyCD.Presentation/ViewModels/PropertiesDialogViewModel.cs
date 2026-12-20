using SkyCD.Core.Catalog;
using SkyCD.Presentation.Localization;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Localization;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Formatting;
using SkyCD.IO.FileSystem;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.MediaCache;
using SkyCD.Text.Formatting;
using SkyCD.UI.Controls.Grids;
using SkyCD.UI.Localization;
using SkyCD.Plugin.Runtime.Security;

namespace SkyCD.Presentation.ViewModels;

public partial class PropertiesDialogViewModel : ObservableObject, IDisposable
{
    public EntryPreviewViewModel? Preview { get; private set; }

    internal void InitializePreview(EntryPreviewViewModel preview, CatalogDocument entry)
    {
        Preview = preview;
        preview.PropertyChanged += OnPreviewPropertyChanged;
        preview.Show(entry);
    }

    private void OnPreviewPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EntryPreviewViewModel.HasPreview)) RefreshTabMetadata();
        if (e.PropertyName == nameof(EntryPreviewViewModel.Fields))
        {
            RefreshInfoProperties();
        }
    }

    [ObservableProperty] private bool hasInternetSourceSettings;
    [ObservableProperty] private decimal internetSourceSyncMinutes;
    [ObservableProperty] private string? internetSourceSyncError;


    private static readonly HashSet<string> HiddenInfoPropertyKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        KnownPropertyKeys.Name,
        KnownPropertyKeys.RealDirectoryName,
        KnownPropertyKeys.Comment,
        // The known/unknown marker only drives whether a size row appears; it is not a catalog property.
        CatalogDocument.SizeKnownPropertyKey,
        // The rating is edited with the star control at the top of the General tab.
        KnownPropertyKeys.Rating
    };

    private static readonly Regex TimestampPattern = new(
        @"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?<offset>Z|[+-][0-9]{2}:[0-9]{2})?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private readonly PropertiesCollection sourceProperties;
    private readonly IStringLocalizer valueLocalizer;
    private readonly string? catalogDescription;
    private readonly long? size;
    private readonly bool sizeKnown;

    public PropertiesDialogViewModel(
        string objectKey,
        string name,
        string iconGlyph,
        string comments,
        PropertiesCollection infoProperties,
        IStringLocalizer? localizer = null,
        long? size = null,
        bool sizeKnown = false)
    {
        ObjectKey = objectKey;
        this.name = name;
        IconGlyph = iconGlyph;
        this.comments = comments;
        this.size = size;
        this.sizeKnown = sizeKnown;
        sourceProperties = new PropertiesCollection(infoProperties);
        catalogDescription = ReadCatalogDescription(sourceProperties);
        valueLocalizer = localizer ?? new PropertyValueLocalizer();
        // Imported or user-entered descriptions render without AI actions even when no provider is available.
        description = catalogDescription is null
            ? null
            : new DescriptionViewModel(catalogDescription, null, objectKey);
        AttachDescription();
        RefreshInfoProperties();
        rating = ReadStoredRating();

        InitializeCoreTabs();
        LocalizationObserver.Observe(this, static vm => vm.RefreshLocalization());
    }

    public System.Collections.ObjectModel.ObservableCollection<CustomPropertyItemViewModel> CustomProperties { get; } = [];
    public bool HasCustomProperties => CustomProperties.Count > 0;

    public System.Collections.ObjectModel.ObservableCollection<TagAssignmentViewModel> TagAssignments { get; } = [];
    public bool HasTagsTab => TagAssignments.Count > 0;

    /// <summary>Unified description surface backing the Description row; absent only when the entry has no description to show.</summary>
    [ObservableProperty] private DescriptionViewModel? description;

    /// <summary>All registered Properties tab sessions, including core and plugin tabs.</summary>
    public System.Collections.ObjectModel.ObservableCollection<PropertiesDetailsTabViewModel> DetailsTabs { get; } = [];
    public bool HasDetailsTabs => DetailsTabs.Count > 0;

    private Func<CorePropertiesTabKind, object>? coreTabContentFactory;
    internal Func<CorePropertiesTabKind, bool>? CoreTabHasChanges { get; set; }
    internal Action<CorePropertiesTabKind>? CommitCoreTab { get; set; }
    internal Func<Func<Task<bool>>, Task<bool>>? CommitTabsTransactionAsync { get; set; }
    internal Action? CancelTabsTransaction { get; set; }

    internal void SetCoreTabContentFactory(Func<CorePropertiesTabKind, object> factory) => coreTabContentFactory = factory;

    private void InitializeCoreTabs()
    {
        ICatalogItemPropertiesTab[] contributions =
        [
            Tab(CorePropertiesTabKind.General, "core.general", AppUiKeys.General, 0, () => true),
            Tab(CorePropertiesTabKind.Info, "core.properties", AppUiKeys.Properties, 1, () => HasInfoTab),
            Tab(CorePropertiesTabKind.Tags, "core.tags", AppUiKeys.Tags, 2, () => HasTagsTab),
            Tab(CorePropertiesTabKind.CustomProperties, "core.custom", AppUiKeys.CustomProperties, 3, () => HasCustomProperties),
            Tab(CorePropertiesTabKind.SourceRefresh, "core.source_refresh", AppUiKeys.SourceRefresh, 4, () => HasInternetSourceSettings),
            Tab(CorePropertiesTabKind.Preview, "core.preview", AppPreviewKeys.PreviewPane, 5, () => Preview?.HasPreview == true)
        ];
        foreach (var contribution in contributions) DetailsTabs.Add(CreateDetailsTab(contribution));

        CorePropertiesTab Tab(CorePropertiesTabKind kind, string key, string title, int order, Func<bool> visible) =>
            new(key, () => LocalizationService.Current.Get(title), order, visible,
                () => (coreTabContentFactory ?? throw new InvalidOperationException("Properties tab content is available only in the desktop host."))(kind),
                () => CoreTabHasChanges?.Invoke(kind) == true,
                () => CommitCoreTab?.Invoke(kind));
    }

    internal void RefreshTabMetadata()
    {
        foreach (var tab in DetailsTabs) tab.RefreshMetadata();
    }

    private static PropertiesDetailsTabViewModel CreateDetailsTab(ICatalogItemPropertiesTab contribution)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contribution.Key);
        ArgumentException.ThrowIfNullOrWhiteSpace(contribution.Title);
        var tab = contribution.CreateTab();
        ArgumentNullException.ThrowIfNull(tab);
        return new PropertiesDetailsTabViewModel(contribution, tab);
    }

    /// <summary>Key of the contributed tab the dialog should select on open, when one was requested.</summary>
    public string? InitialDetailsTabKey { get; set; }

    /// <summary>
    /// Attaches the tabs contributed by enabled plugins for the selected entry, replacing any previously
    /// attached tabs. A failing contribution is isolated so the rest of the dialog still opens.
    /// </summary>
    public void InitializeDetailsTabs(IEnumerable<ICatalogItemPropertiesTab>? contributions)
    {
        foreach (var existing in DetailsTabs.Where(tab => !tab.IsCore).ToArray())
        {
            try { existing.Dispose(); }
            catch (Exception exception) { PluginFailure.Publish(existing.GetType(), "catalog", exception); }
            DetailsTabs.Remove(existing);
        }
        foreach (var contribution in contributions ?? [])
        {
            try
            {
                if (DetailsTabs.Any(tab => string.Equals(tab.Key, contribution.Key, StringComparison.OrdinalIgnoreCase))) continue;
                DetailsTabs.Add(CreateDetailsTab(contribution));
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(typeof(ICatalogItemPropertiesTab), "catalog", exception);
            }
        }

        OnPropertyChanged(nameof(HasDetailsTabs));
    }

    /// <summary>Releases the plugin-owned tab content and the description subscription.</summary>
    public void Dispose()
    {
        if (!DialogAccepted) CancelTabsTransaction?.Invoke();
        CancelTabsTransaction = null;
        DetachDescription();
        DisposeDetailsTabs();
        if (Preview is { } preview)
        {
            preview.PropertyChanged -= OnPreviewPropertyChanged;
            preview.Dispose();
        }
    }

    private void DisposeDetailsTabs()
    {
        foreach (var tab in DetailsTabs)
        {
            try { tab.Dispose(); }
            catch (Exception exception) { PluginFailure.Publish(tab.GetType(), "catalog", exception); }
        }

        DetailsTabs.Clear();
    }

    public bool HasDescription => Description is not null;

    /// <summary>Localized label of the single Description row in the Properties list.</summary>
    public string DescriptionHeader => MediaMetadataValueFormatter.ResolveLabel(KnownPropertyKeys.Description);

    public string IconHeader => MediaMetadataValueFormatter.ResolveLabel(KnownPropertyKeys.Icon);

    /// <summary>Raised with text the view should place on the clipboard.</summary>
    public event Action<string>? CopyTextRequested;

    partial void OnDescriptionChanged(DescriptionViewModel? value)
    {
        // A surface assigned directly (instead of through InitializeDescription) is observed the same way.
        AttachDescription();
        NotifyDescriptionStateChanged();
    }

    /// <summary>
    /// Attaches the offline AI description actions to the unified description field. Imported or
    /// user-entered catalog text keeps winning; AI output only fills an empty description.
    /// </summary>
    public void InitializeDescription(CatalogMetadataWorkflow service, string entryId)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        DetachDescription();
        Description = new DescriptionViewModel(catalogDescription, service, entryId);
    }

    private DescriptionViewModel? attachedDescription;

    private void AttachDescription()
    {
        if (Description is not { } description || ReferenceEquals(attachedDescription, description))
        {
            return;
        }

        DetachDescription();
        attachedDescription = description;
        description.CopyRequested += OnDescriptionCopyRequested;
        description.PropertyChanged += OnDescriptionPropertyChanged;
    }

    private void DetachDescription()
    {
        if (attachedDescription is not { } description)
        {
            return;
        }

        attachedDescription = null;
        description.CopyRequested -= OnDescriptionCopyRequested;
        description.PropertyChanged -= OnDescriptionPropertyChanged;
    }

    private void OnDescriptionCopyRequested(string text) => CopyTextRequested?.Invoke(text);

    private void OnDescriptionPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // The row template binds to the nested surface directly, while the row itself is rebuilt from
        // InfoProperties, which carries the projected description text.
        if (e.PropertyName is nameof(DescriptionViewModel.DescriptionText) or nameof(DescriptionViewModel.HasDescription)
            or nameof(DescriptionViewModel.CanShowGenerate))
        {
            NotifyDescriptionStateChanged();
        }
    }

    private void NotifyDescriptionStateChanged()
    {
        RefreshInfoProperties();
        OnPropertyChanged(nameof(HasDescription));
        OnPropertyChanged(nameof(DescriptionHeader));
    }

    public void ApplyCustomPropertyDefaults(IEnumerable<SkyCD.Documents.CustomPropertyDocument>? properties)
    {
        CustomProperties.Clear();
        foreach (var property in properties ?? [])
        {
            if (string.IsNullOrWhiteSpace(property.Name))
            {
                continue;
            }
            var requestedName = property.Name.Trim();
            var key = sourceProperties.Keys.FirstOrDefault(key => key.Equals(requestedName, StringComparison.Ordinal));
            if (key is null)
            {
                var aliases = sourceProperties.Keys
                    .Where(key => sourceProperties.Comparer.Compare(key, requestedName) == 0 ||
                        key.Equals(requestedName, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                if (aliases.Length > 1)
                {
                    continue;
                }

                key = aliases.SingleOrDefault();
            }

            var name = key ?? requestedName;
            var comparison = key is null ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (IsRatingProperty(name) || CustomProperties.Any(item => item.Name.Equals(name, comparison)))
            {
                continue;
            }
            CustomProperties.Add(new CustomPropertyItemViewModel
            {
                Name = name,
                DefaultValue = key is null ? property.DefaultValue : CatalogPropertyText.Format(sourceProperties[key], CultureInfo.CurrentCulture)
            });
        }
        OnPropertyChanged(nameof(HasCustomProperties));
    }

    public PropertiesCollection GetProperties() => new(BuildPropertyEdits(sourceProperties, includeRating: true, includeCustom: true, useCommittedBaseline: false));

    private float? committedRating;
    private Dictionary<string, string?>? committedCustomProperties;

    internal bool HasRatingChanges => Rating != (committedRating ?? ReadStoredRating());
    internal bool HasCustomPropertyChanges => CustomProperties.Any(property => HasCustomPropertyChange(property, useCommittedBaseline: true));

    private bool HasCustomPropertyChange(CustomPropertyItemViewModel property, bool useCommittedBaseline)
    {
        if (IsRatingProperty(property.Name.Trim())) return false;
        if (useCommittedBaseline && committedCustomProperties?.TryGetValue(property.Name, out var committed) == true)
            return property.DefaultValue != committed;
        return !sourceProperties.TryGetValue(property.Name, out var original) ||
            property.DefaultValue != CatalogPropertyText.Format(original, CultureInfo.CurrentCulture);
    }

    internal void RememberCoreTabCommit(CorePropertiesTabKind kind)
    {
        if (kind == CorePropertiesTabKind.General) committedRating = Rating;
        if (kind == CorePropertiesTabKind.CustomProperties)
            committedCustomProperties = CustomProperties.ToDictionary(property => property.Name, property => (string?)property.DefaultValue, StringComparer.Ordinal);
    }

    internal Dictionary<string, object?> BuildPropertyEdits(PropertiesCollection currentProperties, bool includeRating, bool includeCustom, bool useCommittedBaseline = true)
    {
        var exact = currentProperties.ToDictionary(property => property.Key, property => property.Value,
            StringComparer.Ordinal);
        if (includeRating) ApplyRating(exact, useCommittedBaseline ? committedRating ?? ReadStoredRating() : ReadStoredRating());
        foreach (var property in includeCustom ? CustomProperties : [])
        {
            if (HasCustomPropertyChange(property, useCommittedBaseline)) exact[property.Name] = property.DefaultValue;
        }

        return exact;
    }

    /// <summary>
    /// Lists every reusable tag with the entry's current assignments checked.
    /// Call <see cref="GetAssignedTagIds"/> on confirm; Cancel leaves the
    /// entry untouched because assignment state lives only in this view model.
    /// </summary>
    public void InitializeTags(
        IEnumerable<(string TagId, string Name)> allTags,
        IEnumerable<string> assignedTagIds)
    {
        TagAssignments.Clear();
        var assigned = new HashSet<string>(assignedTagIds ?? [], StringComparer.Ordinal);
        foreach (var (tagId, name) in allTags ?? [])
        {
            if (string.IsNullOrWhiteSpace(tagId))
            {
                continue;
            }

            TagAssignments.Add(new TagAssignmentViewModel(tagId, name ?? tagId, assigned: assigned.Contains(tagId)));
        }
        OnPropertyChanged(nameof(HasTagsTab));
    }

    public IReadOnlyList<string> GetAssignedTagIds() =>
        TagAssignments.Where(item => item.IsAssigned).Select(item => item.TagId).ToArray();

    public string ObjectKey { get; }

    [ObservableProperty] private string name;

    public string IconGlyph { get; }

    public PropertiesCollection InfoProperties { get; private set; } = new();

    public IReadOnlyList<PropertiesRow> InfoRows { get; private set; } = [];

    private void RefreshInfoProperties()
    {
        InfoProperties = BuildInfoProperties(out var storedKeys);
        var storedKeyGroups = storedKeys.Values.ToLookup(key => key, StringComparer.OrdinalIgnoreCase);
        var previewFields = Preview?.Fields ?? [];
        var previewKeyGroups = previewFields.ToLookup(field => field.Key, StringComparer.OrdinalIgnoreCase);
        var captured = previewFields.ToDictionary(field =>
        {
            var matchingKeys = storedKeyGroups[field.Key];
            return matchingKeys.Count() == 1 && previewKeyGroups[field.Key].Count() == 1
                ? matchingKeys.First()
                : field.Key;
        }, StringComparer.Ordinal);
        var rows = new List<PropertiesRow>(InfoProperties.Count + captured.Count);
        foreach (var (label, value) in InfoProperties)
        {
            var isDescription = HasDescription && label.Equals(DescriptionHeader, StringComparison.Ordinal);
            storedKeys.TryGetValue(label, out var key);
            if (string.Equals(key, KnownPropertyKeys.Icon, StringComparison.OrdinalIgnoreCase))
            {
                rows.Add(new PropertiesRow(label, string.Empty, IsIconRow: true));
            }
            else if (key is not null && captured.Remove(key, out var field))
            {
                var displayValue = isDescription || (sizeKnown && size is not null && key == KnownPropertyKeys.Size)
                    ? value?.ToString() ?? string.Empty
                    : field.Value;
                rows.Add(new PropertiesRow(label, displayValue, isDescription, field.Hint, field.IsCopyable));
            }
            else
            {
                rows.Add(new PropertiesRow(label, value?.ToString() ?? string.Empty, isDescription));
            }
        }

        foreach (var field in captured.Values)
        {
            rows.Add(new PropertiesRow(field.Label, field.Value, Hint: field.Hint, IsCopyable: field.IsCopyable));
        }

        InfoRows = rows;
        OnPropertyChanged(nameof(InfoProperties));
        OnPropertyChanged(nameof(InfoRows));
        OnPropertyChanged(nameof(HasInfoTab));
    }

    private void RefreshLocalization()
    {
        if (Preview is { } preview)
        {
            preview.RefreshLocalization();
        }

        RefreshInfoProperties();
        OnPropertyChanged(nameof(DescriptionHeader));
    }

    /// <summary>
    /// Builds the normalized properties plus the single Description row and the entry's size. Both rows are
    /// projected at read time — the description from the stored catalog text or cached AI text, the size from
    /// the document's catalog size — and rebuilt from scratch so refreshed localization and AI updates cannot
    /// duplicate or drop them.
    /// </summary>
    private PropertiesCollection BuildInfoProperties(out Dictionary<string, string> storedKeys)
    {
        var header = DescriptionHeader;
        var sizeLabel = MediaMetadataValueFormatter.ResolveLabel(KnownPropertyKeys.Size);
        var excludedKeys = new HashSet<string>(StringComparer.Ordinal);
        var reservedLabels = new HashSet<string>(StringComparer.Ordinal);

        // These synthetic rows represent stored fields, not every custom property with a similar
        // display label. Resolve their original keys before localizing the remaining rows.
        if (FindStoredInfoProperty(KnownPropertyKeys.Description) is { } descriptionKey)
        {
            excludedKeys.Add(descriptionKey);
        }

        if (FindStoredRatingKey() is { } ratingKey)
        {
            excludedKeys.Add(ratingKey);
        }

        if (size is not null && FindStoredInfoProperty(KnownPropertyKeys.Size) is { } sizeKey)
        {
            excludedKeys.Add(sizeKey);
        }

        var showDescription = Description is { HasDescription: true } or { CanShowGenerate: true };
        if (showDescription)
        {
            reservedLabels.Add(KnownPropertyKeys.Description);
            reservedLabels.Add(header);
        }

        if (size is not null && sizeKnown)
        {
            reservedLabels.Add(KnownPropertyKeys.Size);
            reservedLabels.Add(sizeLabel);
        }

        var rows = NormalizeInfoProperties(sourceProperties, valueLocalizer, excludedKeys, reservedLabels, out storedKeys);
        if (showDescription && Description is { } description)
        {
            var label = rows.ContainsKey(header) ? KnownPropertyKeys.Description : header;
            rows.Add(label, description.DescriptionText);
            storedKeys.Add(label, KnownPropertyKeys.Description);
        }

        if (size is { } bytes && sizeKnown)
        {
            var text = FormatSize(bytes);
            var label = rows.ContainsKey(sizeLabel) ? KnownPropertyKeys.Size : sizeLabel;
            rows.Add(label, text);
            storedKeys.Add(label, KnownPropertyKeys.Size);
        }

        return new PropertiesCollection(rows);
    }

    private string? FindStoredInfoProperty(string name) =>
        sourceProperties.Keys.FirstOrDefault(key => sourceProperties.Comparer.Compare(key, name) == 0);

    private static string FormatSize(long bytes) =>
        $"{SizeFormatting.FormatBytes(bytes, "0.##")} ({FormatExactByteCount((ulong)bytes, CultureInfo.CurrentCulture)})";

    private static string FormatExactByteCount(ulong bytes, CultureInfo culture)
    {
        var unit = LocalizationService.Current.Get(AppPreviewKeys.BytesUnit, culture);
        return $"{bytes.ToString("N0", culture)} {unit}";
    }

    public bool HasInfoTab => InfoRows.Count > 0;

    /// <summary>
    /// Draft rating shown by the star control. Picking or clearing stars changes only this view model; the
    /// catalog entry receives the value through <see cref="GetProperties"/> when the dialog is confirmed, and
    /// Cancel simply drops the view model so the stored rating is restored the next time properties open.
    /// </summary>
    [ObservableProperty]
    private float rating;

    private bool IsRatingProperty(string name) =>
        name.Equals(KnownPropertyKeys.Rating, StringComparison.Ordinal) ||
        name.Equals(FindStoredRatingKey(), StringComparison.Ordinal) ||
        (IsRatingAlias(name) && !sourceProperties.Keys.Contains(name, StringComparer.Ordinal));

    private static bool IsRatingAlias(string name) =>
        !name.Equals(KnownPropertyKeys.Rating, StringComparison.Ordinal) &&
        name.Equals(KnownPropertyKeys.Rating, StringComparison.OrdinalIgnoreCase);

    private string? FindStoredRatingKey()
    {
        string? alias = null;
        var ambiguous = false;
        foreach (var key in sourceProperties.Keys)
        {
            if (key.Equals(KnownPropertyKeys.Rating, StringComparison.Ordinal))
            {
                return key;
            }

            if (IsRatingAlias(key))
            {
                ambiguous |= alias is not null;
                alias = key;
            }
        }

        return ambiguous ? null : alias;
    }

    private float ReadStoredRating()
    {
        if (FindStoredRatingKey() is not { } key)
        {
            return 0;
        }

        var storedValue = Convert.ToString(sourceProperties[key], CultureInfo.InvariantCulture);
        return float.TryParse(storedValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && float.IsFinite(value) && value > 0 ? value : 0;
    }

    private static string? ReadCatalogDescription(PropertiesCollection properties)
    {
        if (!properties.TryGetValue(KnownPropertyKeys.Description, out var value) || value is null)
        {
            return null;
        }

        var text = Convert.ToString(value, CultureInfo.CurrentCulture);
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private void ApplyRating(Dictionary<string, object?> result, float baselineRating)
    {
        if (Rating == baselineRating)
        {
            return;
        }

        if (Rating > 0)
        {
            result[KnownPropertyKeys.Rating] = Rating.ToString(CultureInfo.InvariantCulture);
        }
        else if (result.Keys.Any(IsRatingAlias))
        {
            // An empty exact Rating shadows a historical alias without removing its stored value.
            result[KnownPropertyKeys.Rating] = string.Empty;
        }
        else
        {
            result.Remove(KnownPropertyKeys.Rating);
        }
    }

    [ObservableProperty] private string comments;

    [ObservableProperty] private bool dialogAccepted;

    [ObservableProperty] private PropertiesDetailsTabViewModel? failedDetailsTab;

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        FailedDetailsTab = null;
        foreach (var property in CustomProperties.Where(property => property.IsEditing)) property.CommitEdit();
        var prepared = new List<PropertiesDetailsTabViewModel>();
        foreach (var tab in DetailsTabs)
        {
            try
            {
                if (!tab.IsChanged) continue;
                if (!await tab.ValidateAsync())
                {
                    FailedDetailsTab = tab;
                    return;
                }
                prepared.Add(tab);
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(tab.GetType(), "catalog", exception);
                FailedDetailsTab = tab;
                return;
            }
        }

        async Task<bool> CommitPreparedTabsAsync()
        {
            foreach (var tab in prepared)
            {
                try { await tab.CommitAsync(); }
                catch (Exception exception)
                {
                    PluginFailure.Publish(tab.GetType(), "catalog", exception);
                    FailedDetailsTab = tab;
                    return false;
                }
            }
            return true;
        }

        try
        {
            DialogAccepted = CommitTabsTransactionAsync is { } commit
                ? await commit(CommitPreparedTabsAsync)
                : await CommitPreparedTabsAsync();
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(typeof(PropertiesDialogViewModel), "catalog", exception);
        }
    }

    private static Dictionary<string, object?> NormalizeInfoProperties(
        PropertiesCollection infoProperties,
        IStringLocalizer localizer,
        IReadOnlySet<string> excludedKeys,
        IReadOnlySet<string> reservedLabels,
        out Dictionary<string, string> storedKeys)
    {
        var cultureComparer = StringComparer.CurrentCultureIgnoreCase;
        var rawGroups = infoProperties.Keys.ToLookup(key => key, cultureComparer);
        var visible = infoProperties.Where(property => !excludedKeys.Contains(property.Key) &&
                !CatalogPropertyProtection.IsEncrypted(property.Value) &&
                !IsHiddenInfoProperty(property.Key, rawGroups[property.Key].Skip(1).Any()))
            .Select(property => (property.Key, property.Value, Label: MediaMetadataValueFormatter.ResolveLabel(property.Key)))
            .ToArray();
        var labels = visible.ToLookup(property => property.Label, cultureComparer);
        var culture = CultureInfo.CurrentUICulture;
        var display = new Dictionary<string, object?>(StringComparer.Ordinal);
        storedKeys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value, label) in visible)
        {
            // A localized label may be shared or may be another property's exact name.
            // Use stored names for those rows so every displayed value keeps its identity.
            var displayKey = reservedLabels.Contains(label) || labels[label].Skip(1).Any() ||
                rawGroups[label].Any(other => !other.Equals(key, StringComparison.Ordinal))
                ? key
                : label;
            storedKeys.Add(displayKey, key);
            display.Add(displayKey, NormalizeDisplayValue(key, value, localizer, culture));
        }

        return display;
    }

    private static bool IsHiddenInfoProperty(string key, bool hasExactAliases) =>
        SkyCD.Core.Catalog.InternetSourceRefreshSettings.IsCredentialStorageProperty(key) ||
        (key.Equals(KnownPropertyKeys.Rating, StringComparison.OrdinalIgnoreCase)
            ? key.Equals(KnownPropertyKeys.Rating, StringComparison.Ordinal)
            : hasExactAliases
                ? HiddenInfoPropertyKeys.Contains(key, StringComparer.Ordinal)
                : HiddenInfoPropertyKeys.Contains(key));

    private static string NormalizeDisplayValue(
        string key,
        object? value,
        IStringLocalizer localizer,
        CultureInfo culture)
    {
        var unknownText = ResolveValueText(localizer, ColumnValueKeys.Unknown, "Unknown");
        var yesText = ResolveValueText(localizer, ColumnValueKeys.Yes, "Yes");
        var noText = ResolveValueText(localizer, ColumnValueKeys.No, "No");

        if (value is null)
        {
            return unknownText;
        }

        if ((key.EndsWith(KnownPropertyKeys.Size, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(key, "sizeBytes", StringComparison.OrdinalIgnoreCase)) &&
            value is string or byte or sbyte or short or ushort or int or uint or long or ulong &&
            Convert.ToString(value, CultureInfo.InvariantCulture) is { } rawValue &&
            rawValue.All(char.IsAsciiDigit) &&
            ulong.TryParse(rawValue, NumberStyles.None, CultureInfo.InvariantCulture, out var bytes))
        {
            return $"{SizeFormatting.FormatBytes(bytes, "0.##")} ({FormatExactByteCount(bytes, culture)})";
        }

        if (string.Equals(key, KnownPropertyKeys.Attributes, StringComparison.OrdinalIgnoreCase) &&
            FileAttributesParser.TryParse(value, out var attributes))
        {
            return FileAttributesFormatting.FormatFileAttributes(
                attributes,
                localizationKey =>
                {
                    var localized = localizer[localizationKey];
                    return localized.ResourceNotFound ||
                        string.Equals(localized.Value, localizationKey, StringComparison.Ordinal)
                        ? null
                        : localized.Value;
                });
        }

        if (value is bool boolValue)
        {
            return boolValue ? yesText : noText;
        }

        if (value is DateTimeOffset offsetValue)
        {
            return offsetValue.ToLocalTime().ToString("G", culture);
        }

        if (value is DateTime dateValue)
        {
            return (dateValue.Kind == DateTimeKind.Utc ? dateValue.ToLocalTime() : dateValue).ToString("G", culture);
        }

        var text = CatalogPropertyText.Format(value);
        if (string.IsNullOrWhiteSpace(text))
        {
            return unknownText;
        }

        if (bool.TryParse(text, out var parsedBool))
        {
            return parsedBool ? yesText : noText;
        }

        var timestampMatch = TimestampPattern.Match(text);
        if (timestampMatch.Success)
        {
            if (timestampMatch.Groups["offset"].Success &&
                DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var timestamp))
            {
                return timestamp.ToLocalTime().ToString("G", culture);
            }

            if (!timestampMatch.Groups["offset"].Success &&
                DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var wallClock))
            {
                return wallClock.ToString("G", culture);
            }
        }

        if (string.Equals(text, nameof(CatalogContentsState.NotScanned), StringComparison.OrdinalIgnoreCase))
        {
            var localized = ResolveOptionalValueText(localizer, ColumnValueKeys.NotScanned);
            if (localized is not null)
            {
                return localized;
            }
        }

        if (string.Equals(text, nameof(CatalogContentsState.Incomplete), StringComparison.OrdinalIgnoreCase))
        {
            var localized = ResolveOptionalValueText(localizer, ColumnValueKeys.Incomplete);
            if (localized is not null)
            {
                return localized;
            }
        }

        return text;
    }

    private static string ResolveValueText(IStringLocalizer localizer, string key, string fallback) =>
        ResolveOptionalValueText(localizer, key) ?? fallback;

    private static string? ResolveOptionalValueText(IStringLocalizer localizer, string key)
    {
        var localized = localizer[key];
        return localized.ResourceNotFound || string.Equals(localized.Value, key, StringComparison.Ordinal)
            ? null
            : localized.Value;
    }
}
