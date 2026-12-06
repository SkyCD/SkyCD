namespace SkyCD.UI.Localization;

/// <summary>Translation keys for the catalog browser preview and typed-metadata surface.</summary>
public static class PreviewKeys
{
    public const string PreviewPane = "core.window.preview.pane";
    public const string FieldsHeader = "core.window.preview.fieldsHeader";
    public const string FieldColumn = "core.window.preview.fieldColumn";
    public const string ValueColumn = "core.window.preview.valueColumn";

    public const string StateNoSelection = "core.window.preview.stateNoSelection";
    public const string StateLoading = "core.window.preview.stateLoading";
    public const string StateReady = "core.window.preview.stateReady";
    public const string StateStale = "core.window.preview.stateStale";
    public const string StateUnavailable = "core.window.preview.stateUnavailable";
    public const string StateUnsupported = "core.window.preview.stateUnsupported";
    public const string StateFailed = "core.window.preview.stateFailed";
    public const string StateMissingArtifact = "core.window.preview.stateMissingArtifact";
    public const string StateTooLarge = "core.window.preview.stateTooLarge";

    public const string NoPreviewStored = "core.window.preview.noPreviewStored";
    public const string PreviewNotSupported = "core.window.preview.notSupported";
    public const string PreviewFailed = "core.window.preview.failed";
    public const string PreviewArtifactMissing = "core.window.preview.artifactMissing";
    public const string PreviewTooLarge = "core.window.preview.tooLarge";
    public const string SelectItemToPreview = "core.window.preview.selectItemToPreview";

    public const string OriginCaptured = "core.window.preview.originCaptured";
    public const string OriginUserEdited = "core.window.preview.originUserEdited";
    public const string StaleValueHint = "core.window.preview.staleValueHint";
    public const string CapturedValueHint = "core.window.preview.capturedValueHint";
    public const string FailedValueHint = "core.window.preview.failedValueHint";
    public const string ValueNotAvailable = "core.window.preview.valueNotAvailable";
    public const string CopyValue = "core.window.preview.copyValue";
    public const string CopyValueAutomation = "core.window.preview.copyValueAutomation";

    public const string EntryNameAutomation = "core.window.preview.entryNameAutomation";
    public const string StateAutomation = "core.window.preview.stateAutomation";
    public const string PreviewImageAutomation = "core.window.preview.imageAutomation";
    public const string PreviewTextAutomation = "core.window.preview.textAutomation";
    public const string FieldsAutomation = "core.window.preview.fieldsAutomation";
    public const string ThumbnailAutomation = "core.window.preview.thumbnailAutomation";

    /// <summary>Prefix for optional per-field labels; the raw key is shown when no translation exists.</summary>
    public const string FieldPrefix = "core.metadata.";

    /// <summary>Localized unit word appended to exact byte counts.</summary>
    public const string BytesUnit = FieldPrefix + "bytes";
}
