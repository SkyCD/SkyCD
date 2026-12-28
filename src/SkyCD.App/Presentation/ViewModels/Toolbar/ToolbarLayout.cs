using SkyCD.Presentation.UserInterfaceCommands.Edit;
using SkyCD.Presentation.UserInterfaceCommands.File;
using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Documents;

namespace SkyCD.Presentation.ViewModels;

/// <summary>
/// The toolbar layout contract: which entries are valid, what a fresh install shows and how a saved or
/// hand-edited layout is repaired before it reaches the toolbar.
/// </summary>
public static class ToolbarLayout
{
    public const int MaxItems = 64;

    /// <summary>The default File toolbar contains New, Open, Save, a separator, and Find.</summary>
    public static IReadOnlyList<ToolbarItemDocument> CreateDefault() =>
    [
        ToolbarItemDocument.Command(NewCatalogCommand.Id),
        ToolbarItemDocument.Command(OpenCatalogCommand.Id),
        ToolbarItemDocument.Command(SaveCatalogCommand.Id),
        ToolbarItemDocument.Separator(),
        ToolbarItemDocument.Command(FindCatalogItemsCommand.Id)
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
