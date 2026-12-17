using System;
using System.Collections.Generic;
using SkyCD.Documents;

namespace SkyCD.Presentation.ViewModels;

/// <summary>
/// Stable identifiers of the commands the toolbar can host. A persisted layout refers to these ids, so
/// renaming a command method or moving it between modules never breaks a saved toolbar.
/// </summary>
public static class ToolbarCommandIds
{
    public const string NewCatalog = "new-catalog";
    public const string OpenCatalog = "open-catalog";
    public const string SaveCatalog = "save-catalog";
    public const string SaveCatalogAs = "save-catalog-as";
    public const string Undo = "undo";
    public const string Redo = "redo";
    public const string AddItem = "add-item";
    public const string DeleteItem = "delete-item";
    public const string Properties = "properties";
    public const string ViewTiles = "view-tiles";
    public const string ViewSmallIcons = "view-small-icons";
    public const string ViewLargeIcons = "view-large-icons";
    public const string ViewList = "view-list";
    public const string ViewDetails = "view-details";
    public const string StatusBar = "status-bar";
    public const string Refresh = "refresh";
    public const string Find = "find";
    public const string AdvancedFind = "advanced-find";
    public const string Options = "options";
    public const string Tags = "tags";
    public const string Collections = "collections";
    public const string SaveSearchAsCollection = "save-search-as-collection";

    /// <summary>Every id a persisted layout may reference.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        NewCatalog,
        OpenCatalog,
        SaveCatalog,
        SaveCatalogAs,
        Undo,
        Redo,
        AddItem,
        DeleteItem,
        Properties,
        ViewTiles,
        ViewSmallIcons,
        ViewLargeIcons,
        ViewList,
        ViewDetails,
        StatusBar,
        Refresh,
        Find,
        AdvancedFind,
        Options,
        Tags,
        Collections,
        SaveSearchAsCollection
    ];
}

/// <summary>
/// Keys of the toolbar artwork: each one names the colored Twemoji icon mapped in
/// <c>src/SkyCD.App/Icons/TwemojiToolbarIcons.cs</c>, falling back to the glyph of the same name defined in
/// <c>src/SkyCD.App/Styles/ToolbarIcons.axaml</c>. The view resolves a descriptor's
/// <see cref="ToolbarCommandDescriptor.IconPath"/> through the same key.
/// </summary>
public static class ToolbarIconKeys
{
    public const string NewCatalog = "ToolbarIcon.NewCatalog";
    public const string OpenCatalog = "ToolbarIcon.OpenCatalog";
    public const string SaveCatalog = "ToolbarIcon.SaveCatalog";
    public const string SaveCatalogAs = "ToolbarIcon.SaveCatalogAs";
    public const string Undo = "ToolbarIcon.Undo";
    public const string Redo = "ToolbarIcon.Redo";
    public const string AddItem = "ToolbarIcon.AddItem";
    public const string DeleteItem = "ToolbarIcon.DeleteItem";
    public const string Properties = "ToolbarIcon.Properties";
    public const string ViewTiles = "ToolbarIcon.ViewTiles";
    public const string ViewSmallIcons = "ToolbarIcon.ViewSmallIcons";
    public const string ViewLargeIcons = "ToolbarIcon.ViewLargeIcons";
    public const string ViewList = "ToolbarIcon.ViewList";
    public const string ViewDetails = "ToolbarIcon.ViewDetails";
    public const string StatusBar = "ToolbarIcon.StatusBar";
    public const string Refresh = "ToolbarIcon.Refresh";
    public const string Find = "ToolbarIcon.Find";
    public const string AdvancedFind = "ToolbarIcon.AdvancedFind";
    public const string Options = "ToolbarIcon.Options";
    public const string Tags = "ToolbarIcon.Tags";
    public const string Collections = "ToolbarIcon.Collections";
    public const string SaveSearchAsCollection = "ToolbarIcon.SaveSearchAsCollection";

    private static readonly IReadOnlyDictionary<string, string> LegacyAssetKeys =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["/Assets/new.png"] = NewCatalog,
            ["/Assets/open.png"] = OpenCatalog,
            ["/Assets/save.png"] = SaveCatalog,
        };

    /// <summary>
    /// Translates a legacy raster asset reference from a plugin toolbar descriptor or older persisted
    /// configuration to its stable toolbar key. References that are already keys, or that name another
    /// asset path, are returned trimmed unchanged.
    /// </summary>
    public static string? MigrateLegacyIconReference(string? iconReference)
    {
        if (string.IsNullOrWhiteSpace(iconReference))
        {
            return iconReference;
        }

        var reference = iconReference.Trim();
        return LegacyAssetKeys.TryGetValue(reference, out var key) ? key : reference;
    }
}

/// <summary>
/// The toolbar layout contract: which entries are valid, what a fresh install shows and how a saved or
/// hand-edited layout is repaired before it reaches the toolbar.
/// </summary>
public static class ToolbarLayout
{
    public const int MaxItems = 64;

    /// <summary>New, Open, Save, separator, Find — the toolbar the application shipped with.</summary>
    public static IReadOnlyList<ToolbarItemDocument> CreateDefault() =>
    [
        ToolbarItemDocument.Command(ToolbarCommandIds.NewCatalog),
        ToolbarItemDocument.Command(ToolbarCommandIds.OpenCatalog),
        ToolbarItemDocument.Command(ToolbarCommandIds.SaveCatalog),
        ToolbarItemDocument.Separator(),
        ToolbarItemDocument.Command(ToolbarCommandIds.Find)
    ];

    /// <summary>
    /// Repairs a stored layout: unknown command ids — a command that no longer exists — are dropped, a command
    /// appears at most once, separators never lead, end or repeat, and the entry count is capped. A layout that
    /// contained entries but none survive falls back to the default, so a stale configuration cannot leave the
    /// user without a toolbar; a deliberately emptied layout is kept empty.
    /// </summary>
    public static IReadOnlyList<ToolbarItemDocument> Normalize(
        IEnumerable<ToolbarItemDocument>? layout,
        IReadOnlyCollection<string> knownCommandIds,
        IReadOnlyList<ToolbarItemDocument>? defaultLayout = null)
    {
        ArgumentNullException.ThrowIfNull(knownCommandIds);
        defaultLayout ??= CreateDefault();

        var known = new HashSet<string>(knownCommandIds, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normalized = new List<ToolbarItemDocument>();
        var hadEntries = false;
        foreach (var entry in layout ?? defaultLayout)
        {
            if (entry is null)
            {
                continue;
            }

            hadEntries = true;
            if (normalized.Count == MaxItems)
            {
                break;
            }

            if (IsSeparator(entry))
            {
                if (normalized.Count > 0 && !IsSeparator(normalized[^1]))
                {
                    normalized.Add(ToolbarItemDocument.Separator());
                }

                continue;
            }

            var commandId = entry.CommandId?.Trim();
            if (string.IsNullOrEmpty(commandId) || !known.Contains(commandId) || !seen.Add(commandId))
            {
                continue;
            }

            normalized.Add(ToolbarItemDocument.Command(commandId));
        }

        if (normalized.Count > 0 && IsSeparator(normalized[^1]))
        {
            normalized.RemoveAt(normalized.Count - 1);
        }

        return normalized.Count == 0 && hadEntries && layout is not null
            ? Normalize(null, knownCommandIds, defaultLayout)
            : normalized;
    }

    private static bool IsSeparator(ToolbarItemDocument entry) =>
        string.Equals(entry.Kind, ToolbarItemDocument.SeparatorKind, StringComparison.OrdinalIgnoreCase);
}
