using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Documents;

namespace SkyCD.Presentation.ViewModels;

/// <summary>
/// Stable identifiers of the commands the toolbar can host. A persisted layout refers to these ids, so
/// renaming a command method or moving it between modules never breaks a saved toolbar.
/// </summary>
public static class ToolbarCommandIds
{
    public const string NewCatalog = "skycd.new-catalog";
    public const string OpenCatalog = "skycd.open-catalog";
    public const string SaveCatalog = "skycd.save-catalog";
    public const string SaveCatalogAs = "skycd.save-catalog-as";
    public const string Undo = "skycd.undo";
    public const string Redo = "skycd.redo";
    public const string AddItem = "skycd.add";
    public const string DeleteItem = "skycd.delete.edit";
    public const string Properties = "skycd.properties";
    public const string ViewTiles = "skycd.tiles";
    public const string ViewSmallIcons = "skycd.small-icons";
    public const string ViewLargeIcons = "skycd.large-icons";
    public const string ViewList = "skycd.list-view";
    public const string ViewDetails = "skycd.details-view";
    public const string StatusBar = "skycd.status-bar";
    public const string Refresh = "skycd.refresh";
    public const string Find = "skycd.find";
    public const string AdvancedFind = "advanced-find";
    public const string Options = "skycd.options";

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
        Options
    ];
}

/// <summary>
/// The toolbar layout contract: which entries are valid, what a fresh install shows and how a saved or
/// hand-edited layout is repaired before it reaches the toolbar.
/// </summary>
public static class ToolbarLayout
{
    public const int MaxItems = 64;

    private static readonly Dictionary<string, string> legacyFileCommandIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["add-item"] = ToolbarCommandIds.AddItem,
        ["delete-item"] = ToolbarCommandIds.DeleteItem,
        ["find"] = ToolbarCommandIds.Find,
        ["new-catalog"] = ToolbarCommandIds.NewCatalog,
        ["open-catalog"] = ToolbarCommandIds.OpenCatalog,
        ["options"] = ToolbarCommandIds.Options,
        ["properties"] = ToolbarCommandIds.Properties,
        ["redo"] = ToolbarCommandIds.Redo,
        ["refresh"] = ToolbarCommandIds.Refresh,
        ["save-catalog"] = ToolbarCommandIds.SaveCatalog,
        ["save-catalog-as"] = ToolbarCommandIds.SaveCatalogAs,
        ["status-bar"] = ToolbarCommandIds.StatusBar,
        ["undo"] = ToolbarCommandIds.Undo,
        ["view-details"] = ToolbarCommandIds.ViewDetails,
        ["view-large-icons"] = ToolbarCommandIds.ViewLargeIcons,
        ["view-list"] = ToolbarCommandIds.ViewList,
        ["view-small-icons"] = ToolbarCommandIds.ViewSmallIcons,
        ["view-tiles"] = ToolbarCommandIds.ViewTiles,
    };

    internal static IReadOnlyList<ToolbarItemDocument> NormalizeFileLayout(
        IEnumerable<ToolbarItemDocument>? layout, IReadOnlyCollection<string> knownCommandIds) =>
        Normalize(layout?.Select(entry => entry?.CommandId?.Trim() is { } id
            && legacyFileCommandIds.TryGetValue(id, out var currentId)
                ? ToolbarItemDocument.Command(currentId)
                : entry!), knownCommandIds);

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
