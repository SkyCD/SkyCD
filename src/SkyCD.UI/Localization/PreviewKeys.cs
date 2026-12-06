namespace SkyCD.UI.Localization;

/// <summary>Translation keys for the catalog browser preview and typed-metadata surface.</summary>
public static class PreviewKeys
{
    public const string PreviewPane = "core.window.preview.pane";
    public const string FieldsHeader = "core.window.preview.fields_header";
    public const string FieldColumn = "core.window.preview.field_column";
    public const string ValueColumn = "core.window.preview.value_column";

    public const string StateNoSelection = "core.window.preview.state_no_selection";
    public const string StateLoading = "core.window.preview.state_loading";
    public const string StateReady = "core.window.preview.state_ready";
    public const string StateStale = "core.window.preview.state_stale";
    public const string StateUnavailable = "core.window.preview.state_unavailable";
    public const string StateUnsupported = "core.window.preview.state_unsupported";
    public const string StateFailed = "core.window.preview.state_failed";
    public const string StateMissingArtifact = "core.window.preview.state_missing_artifact";
    public const string StateTooLarge = "core.window.preview.state_too_large";

    public const string NoPreviewStored = "core.window.preview.no_preview_stored";
    public const string PreviewNotSupported = "core.window.preview.not_supported";
    public const string PreviewFailed = "core.window.preview.failed";
    public const string PreviewArtifactMissing = "core.window.preview.artifact_missing";
    public const string PreviewTooLarge = "core.window.preview.too_large";
    public const string SelectItemToPreview = "core.window.preview.select_item_to_preview";

    public const string OriginCaptured = "core.window.preview.origin_captured";
    public const string OriginUserEdited = "core.window.preview.origin_user_edited";
    public const string StaleValueHint = "core.window.preview.stale_value_hint";
    public const string CapturedValueHint = "core.window.preview.captured_value_hint";
    public const string FailedValueHint = "core.window.preview.failed_value_hint";
    public const string ValueNotAvailable = "core.window.preview.value_not_available";
    public const string CopyValue = "core.window.preview.copy_value";
    public const string CopyValueAutomation = "core.window.preview.copy_value_automation";

    public const string EntryNameAutomation = "core.window.preview.entry_name_automation";
    public const string StateAutomation = "core.window.preview.state_automation";
    public const string PreviewImageAutomation = "core.window.preview.image_automation";
    public const string PreviewTextAutomation = "core.window.preview.text_automation";
    public const string FieldsAutomation = "core.window.preview.fields_automation";
    public const string ThumbnailAutomation = "core.window.preview.thumbnail_automation";

    /// <summary>Prefix for optional per-field labels; the raw key is shown when no translation exists.</summary>
    public const string FieldPrefix = "core.column.metadata.";

    /// <summary>Localized unit word appended to exact byte counts.</summary>
    public const string BytesUnit = FieldPrefix + "bytes";
}
