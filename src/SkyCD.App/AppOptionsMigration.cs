using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Couchbase.Lite;
using SkyCD.Database.CouchbaseLite.Mapping;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.App;

/// <summary>
/// One-time startup migration for profiles written before app options used stable ids and non-transient
/// settings. Legacy keys are read from the stored document and removed by saving the canonical document,
/// so the migration is naturally idempotent and older profiles upgrade exactly once.
/// </summary>
internal static class AppOptionsMigration
{
    private const string McpPluginId = "skycd.mcp";
    private const string DefaultToolbarId = "file";

    private static readonly Dictionary<int, string> LegacyTabCategories = new()
    {
        [0] = "plugins",
        [1] = "language",
        [2] = OptionsPluginPage.GetCategoryId(McpPluginId, "server"),
        [3] = "statuses",
        [4] = "custom-properties",
        [6] = OptionsDialogViewModel.ScanCategoryId,
        [7] = OptionsDialogViewModel.DetailsColumnsCategoryId,
        [8] = OptionsDialogViewModel.CollectionsCategoryId,
        [9] = "toolbar",
        [12] = OptionsPluginPage.GetCategoryId(McpPluginId, "tools"),
        [14] = OptionsDialogViewModel.ScanRulesCategoryId,
        [15] = OptionsDialogViewModel.ScanCompletionCategoryId,
        [16] = OptionsDialogViewModel.ScanPerformanceCategoryId,
        [17] = OptionsDialogViewModel.ScanExclusionsCategoryId,
        [18] = OptionsDialogViewModel.ScanNewItemCategoryId
    };

    public static void MigrateAppOptions(AppOptionsDocumentRepository repository, AppOptionsDocument options,
        PluginConfigurationStore settings)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(settings);

        using var raw = repository.Collection.GetDocument(AppOptionsDocument.DocumentId);
        if (raw is null)
        {
            return;
        }

        var legacy = raw.FromDocument<LegacyAppOptionsDocument>() ?? new LegacyAppOptionsDocument();
        var changed = false;

        if (raw.Contains("IncludeExtendedInfo"))
        {
            if (legacy.IncludeExtendedInfo is { } includeMetadata)
            {
                options.IncludeMetadata = includeMetadata;
            }

            changed = true;
        }

        if (legacy.VisibleToolbarIds is null)
        {
            options.VisibleToolbarIds = string.IsNullOrWhiteSpace(options.ActiveToolbarId)
                ? [DefaultToolbarId]
                : [options.ActiveToolbarId];
            changed = true;
        }

        if (raw.Contains("OptionsTabIndex"))
        {
            if (string.IsNullOrWhiteSpace(options.OptionsCategoryId) &&
                LegacyTabCategories.TryGetValue(legacy.OptionsTabIndex ?? 0, out var categoryId))
            {
                options.OptionsCategoryId = categoryId;
            }

            changed = true;
        }

        if (options.OptionsCategoryId is "mcp" or "mcp-tools")
        {
            options.OptionsCategoryId = OptionsPluginPage.GetCategoryId(McpPluginId,
                options.OptionsCategoryId == "mcp-tools" ? "tools" : "server");
            changed = true;
        }

        var pluginSettings = new Dictionary<string, IReadOnlyDictionary<string, string?>>();
        var hasLegacyMcpKey = raw.Contains("IsMcpServerEnabled") || raw.Contains("McpPort") ||
                              raw.Contains("IsMcpStatusIconVisible") || raw.Contains("ExposedMcpTools");
        var hasMigrationFlag = raw.Contains("HasMigratedMcpOptions");
        if (hasLegacyMcpKey || hasMigrationFlag)
        {
            changed = true;
        }

        if (hasLegacyMcpKey && !(hasMigrationFlag && legacy.HasMigratedMcpOptions) &&
            settings.GetSettings(McpPluginId).Count == 0)
        {
            pluginSettings[McpPluginId] = new Dictionary<string, string?>
            {
                ["enabled"] = legacy.IsMcpServerEnabled.ToString(),
                ["show_status_icon"] = legacy.IsMcpStatusIconVisible.ToString(),
                ["port"] = legacy.McpPort.ToString(CultureInfo.InvariantCulture),
                ["exposed_tools"] = legacy.ExposedMcpTools is null
                    ? null
                    : JsonSerializer.Serialize(legacy.ExposedMcpTools)
            };
        }

        if (changed)
        {
            settings.SaveBatch(pluginSettings, () => repository.Save(AppOptionsDocument.DocumentId, options));
        }
    }

    private sealed class LegacyAppOptionsDocument
    {
        public bool? IncludeExtendedInfo { get; set; }
        public List<string>? VisibleToolbarIds { get; set; }
        public int? OptionsTabIndex { get; set; }
        public bool HasMigratedMcpOptions { get; set; }
        public bool IsMcpServerEnabled { get; set; } = true;
        public int McpPort { get; set; } = 8765;
        public bool IsMcpStatusIconVisible { get; set; } = true;
        public List<string>? ExposedMcpTools { get; set; }
    }
}
