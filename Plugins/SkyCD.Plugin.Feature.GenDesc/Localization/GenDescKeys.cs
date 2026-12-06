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

    public const string GenerateNfo = "ui.GenerateNfo";
    public const string GenerateDescription = "ui.GenerateDescription";
    public const string SaveNfoTitle = "ui.SaveNfoTitle";
    public const string DescriptionTitle = "ui.DescriptionTitle";
    public const string Copy = "ui.Copy";
    public const string Close = "ui.Close";
    public const string Copied = "ui.Copied";
    public const string NfoSaved = "ui.NfoSaved";
    public const string NoSelection = "ui.NoSelection";
    public const string FileUnavailable = "ui.FileUnavailable";
    public const string HostUnavailable = "ui.HostUnavailable";
    public const string GenerationFailed = "ui.GenerationFailed";
    public const string SyntaxFailed = "ui.SyntaxFailed";

    public const string OptionsGroup = "ui.OptionsGroup";
    public const string InfoFilesTitle = "ui.InfoFilesTitle";
    public const string PostDescriptionsTitle = "ui.PostDescriptionsTitle";
    public const string OptionsHint = "ui.OptionsHint";
    public const string TemplateList = "ui.TemplateList";
    public const string Id = "ui.Id";
    public const string Language = "ui.Language";
    public const string Version = "ui.Version";
    public const string MimeTypes = "ui.MimeTypes";
    public const string SearchMimeTypes = "ui.SearchMimeTypes";
    public const string Extensions = "ui.Extensions";
    public const string Body = "ui.Body";
    public const string Preview = "ui.Preview";
    public const string New = "ui.New";
    public const string Duplicate = "ui.Duplicate";
    public const string Delete = "ui.Delete";
    public const string Import = "ui.Import";
    public const string Export = "ui.Export";
    public const string Save = "ui.Save";
    public const string Reload = "ui.Reload";
    public const string TemplateActions = "ui.TemplateActions";
    public const string ConfirmDelete = "ui.ConfirmDelete";
    public const string ConfirmDiscard = "ui.ConfirmDiscard";
    public const string DraftPending = "ui.DraftPending";
    public const string CategoryMimeHint = "ui.CategoryMimeHint";
    public const string Saved = "ui.Saved";
    public const string Deleted = "ui.Deleted";
    public const string Imported = "ui.Imported";
    public const string Exported = "ui.Exported";
    public const string InvalidId = "ui.InvalidId";
    public const string InvalidMime = "ui.InvalidMime";
    public const string InvalidExtension = "ui.InvalidExtension";
    public const string EmptyBody = "ui.EmptyBody";
    public const string MissingSelection = "ui.MissingSelection";
    public const string NoPicker = "ui.NoPicker";
    public const string LoadErrors = "ui.LoadErrors";
    public const string PreviewFailed = "ui.PreviewFailed";
    public const string SiteLayout = "ui.SiteLayout";
    public const string SiteLayoutHint = "ui.SiteLayoutHint";
    public const string NfoPreviewLimited = "ui.NfoPreviewLimited";
}
