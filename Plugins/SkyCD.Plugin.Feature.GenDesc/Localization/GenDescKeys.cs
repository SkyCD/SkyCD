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
    public const string NoSelection = "window.general.noSelection";
    public const string FileUnavailable = "message.general.fileUnavailable";
    public const string HostUnavailable = "message.general.hostUnavailable";
    public const string GenerationFailed = "message.general.generationFailed";
    public const string SyntaxFailed = "message.general.syntaxFailed";

    public const string OptionsGroup = "window.options.group";
    public const string InfoFilesTitle = "window.general.infoFilesTitle";
    public const string PostDescriptionsTitle = "window.general.postDescriptionsTitle";
    public const string OptionsHint = "window.options.hint";
    public const string TemplateList = "window.templates.list";
    public const string Id = "window.general.id";
    public const string Language = "window.general.language";
    public const string Version = "window.general.version";
    public const string MimeTypes = "window.general.mimeTypes";
    public const string SearchMimeTypes = "dialog.find.mimeTypes";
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
    public const string ConfirmDelete = "window.general.confirmDelete";
    public const string ConfirmDiscard = "window.general.confirmDiscard";
    public const string DraftPending = "window.general.draftPending";
    public const string CategoryMimeHint = "window.general.categoryMimeHint";
    public const string Saved = "window.general.saved";
    public const string Deleted = "window.general.deleted";
    public const string Imported = "window.general.imported";
    public const string Exported = "window.general.exported";
    public const string InvalidId = "window.general.invalidId";
    public const string InvalidMime = "window.general.invalidMime";
    public const string InvalidExtension = "window.general.invalidExtension";
    public const string EmptyBody = "window.general.emptyBody";
    public const string MissingSelection = "window.general.missingSelection";
    public const string NoPicker = "window.general.noPicker";
    public const string LoadErrors = "window.general.loadErrors";
    public const string PreviewFailed = "message.general.previewFailed";
    public const string SiteLayout = "window.general.siteLayout";
    public const string SiteLayoutHint = "window.general.siteLayoutHint";
    public const string NfoPreviewLimited = "dialog.nfo.previewLimited";
}
