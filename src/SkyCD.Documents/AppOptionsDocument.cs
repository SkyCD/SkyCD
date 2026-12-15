using SkyCD.Database.CouchbaseLite.Attributes;
using SkyCD.Documents.Repository;

namespace SkyCD.Documents;

[CouchbaseDocument("settings", typeof(AppOptionsDocumentRepository))]
public sealed class AppOptionsDocument
{
    public System.Collections.Generic.List<CustomPropertyDocument> CustomProperties { get; set; } = [];
    public System.Collections.Generic.List<MimeTypeMappingDocument> MimeTypeMappings { get; set; } = [];

    // Null applies the built-in rules. An empty list means no fields are required for any file type.
    public System.Collections.Generic.List<RequiredFieldRuleDocument>? RequiredFieldRules { get; set; }

    public const string DocumentId = "app-options";

    public WindowOptionsDocument Window { get; set; } = new();

    public bool IsStatusBarVisible { get; set; } = true;

    public BrowserOptionsDocument Browser { get; set; } = new();

    /// <summary>
    /// Customized toolbar layout. <c>null</c> means the default layout has never been changed; an empty list is
    /// a toolbar the user deliberately cleared.
    /// </summary>
    public System.Collections.Generic.List<ToolbarItemDocument>? Toolbar { get; set; }

    public string? ActiveToolbarId { get; set; }

    /// <summary>Null denotes legacy settings that stored only the selected toolbar.</summary>
    public System.Collections.Generic.List<string>? VisibleToolbarIds { get; set; }

    public System.Collections.Generic.List<string> TopToolbarIds { get; set; } = [];

    public System.Collections.Generic.List<string> BottomToolbarIds { get; set; } = [];

    public System.Collections.Generic.List<ToolbarPositionDocument> ToolbarPositions { get; set; } = [];

    public System.Collections.Generic.List<PluginToolbarLayoutDocument> PluginToolbarLayouts { get; set; } = [];

    public const int DefaultPluginInstallRetryCount = 5;

    public int PluginInstallRetryCount { get; set; } = DefaultPluginInstallRetryCount;

    public string? ProtectedCatalogPassword { get; set; }

    public string PluginPath { get; set; } = string.Empty;

    /// <summary>Repository manifests the user added beside the built-in catalog; <c>null</c> means none.</summary>
    public System.Collections.Generic.List<string>? PluginRepositorySources { get; set; }

    public string Language { get; set; } = "English";

    public int OptionsTabIndex { get; set; }

    public string? OptionsCategoryId { get; set; }

    public bool IsInstalledSectionExpanded { get; set; } = true;

    public bool IsMarketplaceSectionExpanded { get; set; }

    /// <summary>Stable key of the About window tab selected last; <c>null</c> means the default tab.</summary>
    public string? AboutTabKey { get; set; }

    public string? AddToListPage { get; set; }
    public string? AddToListInternetProtocol { get; set; }
    public string? AddToListInternetAccount { get; set; }
    public string? AddToListCaptureProvider { get; set; }
    public string? AddToListCaptureKind { get; set; }

    public int AppStartCount { get; set; }

    public string LastOpenedCatalogPath { get; set; } = string.Empty;

    /// <summary>Format id used by the last successful catalog export; <c>null</c> means none yet.</summary>
    public string? LastExportFormatId { get; set; }

    public bool IsMcpServerEnabled { get; set; } = true;

    public int McpPort { get; set; } = 8765;

    public bool IsMcpStatusIconVisible { get; set; } = true;

    /// <summary>MCP tool names the server exposes; <c>null</c> exposes every discovered tool, an empty list exposes none.</summary>
    public System.Collections.Generic.List<string>? ExposedMcpTools { get; set; }

    public bool IsBackgroundMediaSyncEnabled { get; set; }

    public bool SkipSymbolicLinks { get; set; } = false;

    public string HiddenSystemFilePolicy { get; set; } = "Include";

    public bool SkipRecycleBins { get; set; } = true;

    public bool SkipWellKnownSystemFolders { get; set; } = true;

    public bool SkipEmptyFolders { get; set; } = false;

    public bool SkipOnlineOnlyCloudFiles { get; set; } = false;

    /// <summary>Collect metadata for newly found items with the enabled metadata plugins.</summary>
    public bool IncludeMetadata { get; set; } = true;

    /// <summary>
    /// Legacy name of <see cref="IncludeMetadata"/> (issue #2508). Read once to migrate the stored
    /// preference; never persisted (transient on write).
    /// </summary>
    [CouchbaseTransient]
    [System.Obsolete("Renamed to IncludeMetadata (issue #2508).")]
    public bool IncludeExtendedInfo
    {
        get => IncludeMetadata;
        set => IncludeMetadata = value;
    }

    /// <summary>
    /// How scan worker counts are chosen: <c>Automatic</c> (source and system load aware) or
    /// <c>Manual</c> (explicit count).
    /// </summary>
    public string ScanConcurrencyMode { get; set; } = "Automatic";

    /// <summary>Worker count used when <see cref="ScanConcurrencyMode"/> is <c>Manual</c>.</summary>
    public int ScanConcurrencyManualWorkers { get; set; } = 2;

    /// <summary>Maximum share of logical processors automatic scanning may use on an idle machine.</summary>
    public int ScanConcurrencyCpuSharePercent { get; set; } = 80;

    /// <summary>System-wide CPU usage at which automatic scanning starts shrinking the pool.</summary>
    public int ScanConcurrencyLoadShrinkPercent { get; set; } = 70;

    /// <summary>System-wide CPU usage at which automatic scanning drops to one worker.</summary>
    public int ScanConcurrencyLoadSuspendPercent { get; set; } = 85;

    /// <summary>Show the collected scan errors and warnings once a scan finishes.</summary>
    public bool ShowScanErrorsAfterScan { get; set; } = true;

    /// <summary>Write scan errors into the comment of every affected catalog entry.</summary>
    public bool SaveScanErrorsToComments { get; set; } = false;

    /// <summary>Eject the scanned medium once the scan finishes successfully, where the platform and drive allow it.</summary>
    public bool EjectMediaAfterScan { get; set; } = false;

    /// <summary>Bring the main window to the foreground once the scan finishes successfully.</summary>
    public bool ActivateMainWindowAfterScan { get; set; } = false;

    /// <summary>Play a sound once the scan finishes successfully.</summary>
    public bool PlaySoundAfterScan { get; set; } = false;

    /// <summary>Files larger than this are skipped by AI description scanning. Default: 1 GiB.</summary>
    public long AiScanMaxFileSizeBytes { get; set; } = 1024L * 1024L * 1024L;

    /// <summary>Selected AI description implementation id; the ACP agent is used when unset.</summary>
    public string AiDescriptionImplementation { get; set; } = "acp";

}
