using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.GenDesc.Localization;

/// <summary>Short localization keys owned by GenDesc, resolved in <see cref="Namespace"/>.</summary>
public static class GenDescKeys
{
    /// <summary>Translation namespace for this plugin, derived like the host registry derives it.</summary>
    public static readonly string Namespace = TranslationNamespace.FromAssemblyName(
        typeof(GenDescKeys).Assembly.GetName().Name, PluginId);

    /// <summary>Short-key lookups in <see cref="Namespace"/>.</summary>
    public static readonly ILocalizationScope Text = LocalizationService.Current.ForNamespace(Namespace);

    // Plugin id from AssemblyInfo.cs; used only when the assembly falls outside the SkyCD.Plugin.* convention.
    private const string PluginId = "skycd.ai-gendesc";

    public const string GenerateNfo = "menu.catalog.nfo";
    public const string GenerateDescription = "menu.catalog.description";
    public const string SaveNfoTitle = "dialog.nfo.title";
    public const string DescriptionTitle = "dialog.description.title";
    public const string Copy = "common.copy";
    public const string Close = "common.close";
    public const string Copied = "window.general.copied";
    public const string NfoSaved = "dialog.nfo.saved";
    public const string NoSelection = "window.general.no_selection";
    public const string FileUnavailable = "message.general.file_unavailable";
    public const string HostUnavailable = "message.general.host_unavailable";
    public const string GenerationFailed = "message.general.generation_failed";
    public const string SyntaxFailed = "message.general.syntax_failed";

    public const string OptionsGroup = "window.options.group";
    public const string InfoFilesTitle = "window.general.info_files_title";
    public const string PostDescriptionsTitle = "window.general.post_descriptions_title";
    public const string OptionsHint = "window.options.hint";
    public const string TemplateList = "window.templates.list";
    public const string Id = "window.general.id";
    public const string Language = "window.general.language";
    public const string Version = "window.general.version";
    public const string MimeTypes = "window.general.mime_types";
    public const string SearchMimeTypes = "dialog.find.mime_types";
    public const string Extensions = "window.general.extensions";
    public const string Body = "window.general.body";
    public const string Preview = "window.general.preview";
    public const string New = "common.new";
    public const string Duplicate = "message.general.duplicate";
    public const string Delete = "common.delete";
    public const string Import = "window.general.import";
    public const string Export = "window.general.export";
    public const string Save = "common.save";
    public const string Reload = "common.reload";
    public const string TemplateActions = "window.templates.actions";
    public const string ConfirmDelete = "window.general.confirm_delete";
    public const string ConfirmDiscard = "window.general.confirm_discard";
    public const string DraftPending = "window.general.draft_pending";
    public const string CategoryMimeHint = "window.general.category_mime_hint";
    public const string Saved = "window.general.saved";
    public const string Deleted = "window.general.deleted";
    public const string Imported = "window.general.imported";
    public const string Exported = "window.general.exported";
    public const string InvalidId = "window.general.invalid_id";
    public const string InvalidMime = "window.general.invalid_mime";
    public const string InvalidExtension = "window.general.invalid_extension";
    public const string EmptyBody = "window.general.empty_body";
    public const string MissingSelection = "window.general.missing_selection";
    public const string NoPicker = "window.general.no_picker";
    public const string LoadErrors = "window.general.load_errors";
    public const string PreviewFailed = "message.general.preview_failed";
    public const string SiteLayout = "window.general.site_layout";
    public const string SiteLayoutHint = "window.general.site_layout_hint";
    public const string NfoPreviewLimited = "dialog.nfo.preview_limited";
}
