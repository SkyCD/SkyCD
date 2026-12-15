using System;
using SkyCD.SDK.Localization;
using SkyCD.Plugin.Feature.GenDesc.Exceptions;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.GenDesc.Localization;

/// <summary>Short localization keys owned by GenDesc, resolved in <see cref="Namespace"/>.</summary>
public static class GenDescKeys
{
    /// <summary>Translation namespace for this plugin, derived like the host registry derives it.</summary>
    public static readonly string Namespace = CatalogNamespace;

    internal const string CatalogNamespace = "plugins.feature.gendesc";

    /// <summary>Short-key lookups in <see cref="Namespace"/>.</summary>
    public static readonly ILocalizationScope Text = LocalizationService.Current.ForNamespace(Namespace);

    internal static string DescribeException(Exception exception, ILocalizationService? localizer = null)
    {
        localizer ??= LocalizationService.Current;
        if (exception is GenDescGenerationException { InnerException: InvalidOperationException providerFailure })
        {
            var owner = providerFailure.GetType().Assembly.GetName().Name;
            if (owner?.StartsWith("SkyCD.Plugin.", StringComparison.Ordinal) == true)
            {
                var providerNamespace = TranslationNamespace.FromAssemblyName(owner, owner);
                var providerText = localizer.DescribeExceptionInNamespace(providerFailure, providerNamespace);
                if (providerText != providerFailure.Message)
                {
                    return providerText;
                }
            }
        }

        var scope = localizer.ForNamespace(Namespace);
        object[] arguments = exception switch
        {
            GenDescGenerationException generation => [DescribeDetail(scope, generation.Reason, generation.Translation)],
            TemplateStorageException storage => [DescribeDetail(scope, storage.Detail, storage.Translation)],
            TemplateSyntaxException { Line: int line } syntax => [scope.Format("message.general.template_error_line", line, syntax.Detail)],
            TemplateSyntaxException syntax => [DescribeDetail(scope, syntax.Detail, syntax.Translation)],
            _ => []
        };
        return localizer.DescribeExceptionInNamespace(exception, Namespace, arguments);
    }

    private static string DescribeDetail(ILocalizationScope scope, string fallback, TemplateFailureTranslation? translation)
    {
        if (translation is null)
        {
            return fallback;
        }

        var key = "message.template_editor.exception_details." + translation.Key;
        var text = scope.Format(key, translation.Arguments);
        return text == key ? fallback : text;
    }

    public const string GenerateNfo = "menu.catalog.nfo";
    public const string GenerateDescription = "menu.catalog.description";
    public const string SaveNfoTitle = "dialog.nfo.title";
    public const string DescriptionTitle = "dialog.description.title";
    public const string Copy = "common.copy";
    public const string Close = "common.close";
    public const string Copied = "window.options.copied";
    public const string NfoSaved = "dialog.nfo.saved";
    public const string NoSelection = "window.options.no_selection";
    public const string FileUnavailable = "message.general.file_unavailable";
    public const string HostUnavailable = "message.general.host_unavailable";
    public const string GenerationFailed = "message.general.generation_failed";
    public const string SyntaxFailed = "message.general.syntax_failed";

    public const string OptionsGroup = "window.options.group";
    public const string InfoFilesTitle = "window.options.info_files_title";
    public const string PostDescriptionsTitle = "window.options.post_descriptions_title";
    public const string OptionsHint = "window.options.hint";
    public const string TemplateList = "window.templates.list";
    public const string Id = "window.options.id";
    public const string Language = "window.options.language";
    public const string Version = "window.options.version";
    public const string MimeTypes = "window.options.mime_types";
    public const string SearchMimeTypes = "dialog.find.mime_types";
    public const string Extensions = "window.options.extensions";
    public const string Body = "window.options.body";
    public const string Preview = "window.options.preview";
    public const string New = "common.new";
    public const string Duplicate = "message.general.duplicate";
    public const string Delete = "common.delete";
    public const string Import = "window.options.import";
    public const string Export = "window.options.export";
    public const string Save = "common.save";
    public const string Reload = "common.reload";
    public const string TemplateActions = "window.templates.actions";
    public const string ConfirmDelete = "window.options.confirm_delete";
    public const string ConfirmDiscard = "window.options.confirm_discard";
    public const string DraftPending = "window.options.draft_pending";
    public const string CategoryMimeHint = "window.options.category_mime_hint";
    public const string Saved = "window.options.saved";
    public const string Deleted = "window.options.deleted";
    public const string Imported = "window.options.imported";
    public const string Exported = "window.options.exported";
    public const string InvalidId = "window.options.invalid.id";
    public const string InvalidMime = "window.options.invalid.mime";
    public const string InvalidExtension = "window.options.invalid.extension";
    public const string EmptyBody = "window.options.empty_body";
    public const string MissingSelection = "window.options.missing_selection";
    public const string NoPicker = "window.options.no_picker";
    public const string LoadErrors = "window.options.load_errors";
    public const string PreviewFailed = "message.general.preview_failed";
    public const string SiteLayout = "window.options.site_layout.label";
    public const string SiteLayoutHint = "window.options.site_layout.hint";
    public const string NfoPreviewLimited = "dialog.nfo.preview_limited";
}
