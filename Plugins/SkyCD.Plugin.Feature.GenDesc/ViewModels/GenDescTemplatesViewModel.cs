using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Plugin.Feature.GenDesc.Exceptions;
using SkyCD.Plugin.Feature.GenDesc.Localization;
using SkyCD.Plugin.Feature.GenDesc.Models;
using SkyCD.Plugin.Feature.GenDesc.Parsing;
using SkyCD.Plugin.Feature.GenDesc.Rendering;
using SkyCD.Plugin.Feature.GenDesc.Views;
using SkyCD.Plugin.OnlineMetadata.Models;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.UI.Controls.Selectors.MultiSelectDropdown;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.GenDesc.ViewModels;

/// <summary>
/// Edits the GenDesc templates of one fixed kind, including header fields, highlighted body text, preview,
/// and import/export of individual template files.
/// </summary>
public sealed partial class GenDescTemplatesViewModel : ObservableObject
{
    private static readonly Regex IdPattern = new("^[a-z0-9][a-z0-9._-]*$", RegexOptions.CultureInvariant);
    private static readonly GenDescFileType TemplateFileType = new("GenDesc templates", "*.tpl");
    private static readonly Dictionary<string, string> LanguageNames =
        CultureInfo.GetCultures(CultureTypes.NeutralCultures | CultureTypes.SpecificCultures)
            .Where(culture => culture.Name.Length > 0)
            .ToDictionary(culture => culture.Name, culture => culture.DisplayName, StringComparer.OrdinalIgnoreCase);
    private readonly string directory;
    private readonly string templateKind;
    private readonly IMimeTypeRegistry? mimeTypes;
    private bool applyingMimeChoices;
    private TemplateStore store;
    private bool suppressPreview;
    private bool syncingTreeSelection;
    private readonly Dictionary<string, TemplateInfo> drafts = new(StringComparer.OrdinalIgnoreCase);
    private TemplateInfo? editorBaseline;
    private string? editorDraftKey;

    public GenDescTemplatesViewModel(string templateKind, string? directory = null, IMimeTypeRegistry? mimeTypes = null)
    {
        this.templateKind = TemplateInfo.NormalizeKind(templateKind);
        this.directory = directory ?? GenDescTemplatePaths.DefaultDirectory;
        this.mimeTypes = mimeTypes;
        store = GenDescTemplatePaths.LoadAndSeed(directory);
        RefreshList();
        RefreshMimeChoices();
    }

    [ObservableProperty] private IReadOnlyList<MultiSelectOptionItem> mimeChoices = [];
    [ObservableProperty] private IReadOnlyList<MultiSelectOptionItem> visibleCategoryMimeChoices = [];
    [ObservableProperty] private string categoryMimeSearch = string.Empty;
    private IReadOnlyList<MultiSelectOptionItem> categoryMimeChoices = [];

    partial void OnCategoryMimeSearchChanged(string value) =>
        VisibleCategoryMimeChoices = categoryMimeChoices.Where(item =>
            item.Label.Contains(value.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();

    private IEnumerable<TemplateInfo> TemplatesInCategory(GenDescTemplateTreeNode category) =>
        Templates.Where(template => template.Site == category.Site && template.Category == category.Category)
            .Select(template => drafts.GetValueOrDefault(template.Id, template));

    private void LoadCategoryMimeChoices(GenDescTemplateTreeNode category)
    {
        foreach (var choice in categoryMimeChoices)
        {
            choice.PropertyChanged -= OnCategoryMimeChoiceChanged;
        }

        var registered = mimeTypes?.GetMimeTypes() ?? [];
        var templates = TemplatesInCategory(category).ToArray();
        var selected = templates.SelectMany(template => template.MimeList).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var extensions = templates.Where(template => template.MimeList.Count == 0)
            .SelectMany(template => template.ExtensionList).ToHashSet(StringComparer.OrdinalIgnoreCase);
        selected.UnionWith(registered.Where(row => row.Extensions.Any(extensions.Contains)).Select(row => row.MimeType));
        categoryMimeChoices = registered.Select(row => row.MimeType)
            .Concat(registered.Select(row => row.MimeType[..row.MimeType.IndexOf('/')] + "/*"))
            .Concat(selected).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(selected.Contains).ThenBy(label => label, StringComparer.OrdinalIgnoreCase)
            .Select(label => new MultiSelectOptionItem { Label = label, IsSelected = selected.Contains(label) }).ToArray();
        foreach (var choice in categoryMimeChoices)
        {
            choice.PropertyChanged += OnCategoryMimeChoiceChanged;
        }

        OnCategoryMimeSearchChanged(CategoryMimeSearch);
    }

    private void OnCategoryMimeChoiceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MultiSelectOptionItem.IsSelected) || SelectedTreeNode is not { IsCategory: true } category)
        {
            return;
        }

        var selected = string.Join(' ', categoryMimeChoices.Where(item => item.IsSelected).Select(item => item.Label));
        foreach (var template in TemplatesInCategory(category).ToArray())
        {
            drafts[template.Id] = template with { MimeTypes = selected, Extensions = string.Empty };
            if (template.Id == EditorId)
            {
                EditorMime = selected;
                EditorExtensions = string.Empty;
            }
        }

        StatusText = LocalizationService.Current.Get(GenDescKeys.DraftPending);
    }

    public bool HasLegacyExtensionFilter => !string.IsNullOrWhiteSpace(EditorExtensions);

    internal void RefreshMimeChoices()
    {
        if (applyingMimeChoices)
        {
            return;
        }

        var registered = mimeTypes?.GetMimeTypes() ?? [];
        var selected = SplitTokens(EditorMime).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (selected.Count == 0 && HasLegacyExtensionFilter)
        {
            var suffixes = SplitTokens(EditorExtensions).ToHashSet(StringComparer.OrdinalIgnoreCase);
            selected.UnionWith(registered.Where(row => row.Extensions.Any(suffixes.Contains)).Select(row => row.MimeType));
        }

        var available = registered.Select(row => row.MimeType)
            .Concat(registered.Select(row => row.MimeType[..row.MimeType.IndexOf('/')] + "/*"))
            .Concat(selected).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);
        foreach (var choice in MimeChoices)
        {
            choice.PropertyChanged -= OnMimeChoiceChanged;
        }

        MimeChoices = available.Select(label => new MultiSelectOptionItem { Label = label, IsSelected = selected.Contains(label) }).ToArray();
        foreach (var choice in MimeChoices)
        {
            choice.PropertyChanged += OnMimeChoiceChanged;
        }
    }

    partial void OnEditorMimeChanged(string value) => RefreshMimeChoices();

    partial void OnEditorExtensionsChanged(string value)
    {
        RefreshMimeChoices();
    }

    private void OnMimeChoiceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MultiSelectOptionItem.IsSelected))
        {
            return;
        }

        applyingMimeChoices = true;
        try
        {
            EditorMime = string.Join(' ', MimeChoices.Where(choice => choice.IsSelected).Select(choice => choice.Label));
            EditorExtensions = string.Empty;
        }
        finally { applyingMimeChoices = false; }
    }

    public string TemplateDirectory => directory;
    public bool IsNfoPage => templateKind == TemplateInfo.NfoKind;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditorBreadcrumb))]
    private bool isEditingSiteLayout;

    [ObservableProperty]
    private bool isNfoPreviewLimited;

    public ObservableCollection<TemplateInfo> Templates { get; } = [];

    [ObservableProperty]
    private IReadOnlyList<GenDescTemplateTreeNode> templateTree = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingCategory))]
    private GenDescTemplateTreeNode? selectedTreeNode;

    public bool IsEditingCategory => SelectedTreeNode?.IsCategory == true;

    [ObservableProperty]
    private TemplateInfo? selectedTemplate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditorBreadcrumb))]
    private string editorId = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditorBreadcrumb))]
    private string editorCategory = TemplateInfo.GeneralCategory;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditorBreadcrumb))]
    private string editorLanguage = "en";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditorBreadcrumb))]
    private string editorSite = TemplateInfo.DefaultSite;

    public string EditorBreadcrumb => IsEditingSiteLayout
        ? EditorSite
        : string.Join(" › ", EditorSite, CategoryTitle(EditorCategory),
            LanguageNames.GetValueOrDefault(EditorLanguage, EditorLanguage)) +
            (EditorId.Length > 0 && store.Find(EditorId) is null ? " › " + EditorId : string.Empty);

    [ObservableProperty]
    private string editorVersion = "1";

    [ObservableProperty]
    private string editorMime = string.Empty;

    [ObservableProperty]
    private string editorExtensions = string.Empty;

    [ObservableProperty]
    private string editorBody = string.Empty;

    [ObservableProperty]
    private string previewText = string.Empty;

    [ObservableProperty]
    private string statusText = string.Empty;

    [ObservableProperty]
    private string errorText = string.Empty;

    [ObservableProperty]
    private string previewError = string.Empty;

    partial void OnSelectedTemplateChanged(TemplateInfo? value)
    {
        if (!syncingTreeSelection)
        {
            syncingTreeSelection = true;
            SelectedTreeNode = FindTemplateNode(value);
            syncingTreeSelection = false;
        }

        if (value is null)
        {
            return;
        }

        CaptureDraft();
        var baseline = store.Find(value.Id);
        LoadEditor(drafts.GetValueOrDefault(value.Id, value), baseline, baseline is null ? value.Id : null);
    }

    private void LoadEditor(TemplateInfo value, TemplateInfo? baseline, string? draftKey = null)
    {
        suppressPreview = true;
        EditorId = value.Id;
        EditorCategory = value.Category;
        EditorLanguage = value.Language;
        EditorSite = value.Site;
        EditorVersion = value.Version;
        EditorMime = value.MimeTypes;
        EditorExtensions = value.Extensions;
        IsEditingSiteLayout = value.Kind == TemplateInfo.NfoLayoutKind;
        EditorBody = value.Body;
        editorBaseline = baseline;
        editorDraftKey = draftKey;
        suppressPreview = false;
        StatusText = string.Empty;
        ErrorText = string.Empty;
        UpdatePreview();
    }

    partial void OnSelectedTreeNodeChanged(GenDescTemplateTreeNode? value)
    {
        if (syncingTreeSelection || value is null)
        {
            return;
        }

        syncingTreeSelection = true;
        SelectedTemplate = value.Template;
        syncingTreeSelection = false;

        if (value.IsCategory)
        {
            CaptureDraft();
            CategoryMimeSearch = string.Empty;
            LoadCategoryMimeChoices(value);
            StatusText = string.Empty;
            ErrorText = string.Empty;
            return;
        }

        if (IsNfoPage && value.Category is null)
        {
            CaptureDraft();
            var layout = FindSiteLayout(value.Site);
            var baseline = store.FindNfoLayout(value.Site);
            if (layout is null)
            {
                layout = new TemplateInfo(UniqueId("site-layout"), TemplateInfo.NfoLayoutKind,
                    TemplateInfo.GeneralCategory, "en", value.Site, "1", string.Empty, string.Empty,
                    NfoTemplateInheritance.StarterLayout);
                baseline = layout;
            }

            LoadEditor(layout, baseline);
        }
    }

    partial void OnEditorBodyChanged(string value) => UpdatePreview();

    [RelayCommand]
    private void New()
    {
        var section = SelectedTreeNode;
        CaptureDraft();
        var mime = section is { IsCategory: true }
            ? string.Join(' ', categoryMimeChoices.Where(choice => choice.IsSelected).Select(choice => choice.Label))
            : string.Empty;
        var body = IsNfoPage
            ? "{{ default(\"Title\", Name) }}{{ if Year }} ({{ Year }}){{ end }}\n\n{{ if has(\"Plot\") }}{{ Plot }}{{ end }}\n"
            : "[b]{{ default(\"Title\", Name) }}{{ if Year }} ({{ Year }}){{ end }}[/b]\n\n{{ if has(\"Plot\") }}{{ Plot }}{{ end }}\n";
        StageTemplate(new TemplateInfo(UniqueId("custom-template"), templateKind,
            section?.Category ?? TemplateInfo.GeneralCategory, section?.Language ?? "en",
            section?.Site ?? TemplateInfo.DefaultSite, "1", mime, string.Empty, body));
    }

    [RelayCommand]
    private void Duplicate()
    {
        if (SelectedTemplate is not { } template)
        {
            ErrorText = LocalizationService.Current.Get(GenDescKeys.MissingSelection);
            return;
        }

        CaptureDraft();
        template = ReadEditor();
        StageTemplate(template with { Id = UniqueId(template.Id + "-copy") });
    }

    private void StageTemplate(TemplateInfo template)
    {
        drafts[template.Id] = template;
        RefreshList(template.Id);
        StatusText = LocalizationService.Current.Get(GenDescKeys.DraftPending);
    }

    [RelayCommand]
    private void Delete()
    {
        if (SelectedTemplate is not { } template)
        {
            ErrorText = LocalizationService.Current.Get(GenDescKeys.MissingSelection);
            return;
        }

        try
        {
            if (store.Find(template.Id) is { } saved)
            {
                store.Delete(saved);
            }

            drafts.Remove(template.Id);
            EditorId = string.Empty;
            editorBaseline = null;
            editorDraftKey = null;
            SelectedTemplate = null;
            RefreshList();
            StatusText = LocalizationService.Current.Get(GenDescKeys.Deleted);
        }
        catch (Exception exception) when (exception is TemplateStorageException or IOException or UnauthorizedAccessException)
        {
            ErrorText = exception.Message;
        }
    }

    [RelayCommand]
    private void Save() => SaveDrafts();

    internal bool SaveDrafts()
    {
        CaptureDraft();
        if (drafts.Count == 0)
        {
            return true;
        }

        var pending = new List<TemplateInfo>(drafts.Count);
        foreach (var (key, draft) in drafts)
        {
            if (!TryValidate(draft, out var template))
            {
                var error = ErrorText;
                if (!string.Equals(key, editorDraftKey ?? EditorId, StringComparison.OrdinalIgnoreCase) || IsEditingCategory)
                {
                    if (draft.Kind == TemplateInfo.NfoLayoutKind)
                    {
                        SelectedTreeNode = TemplateTree.FirstOrDefault(node => node.Site == draft.Site);
                    }
                    else
                    {
                        var templateNode = FindTemplateNode(Templates.FirstOrDefault(candidate =>
                            string.Equals(candidate.Id, key, StringComparison.OrdinalIgnoreCase)));
                        SelectedTreeNode = templateNode;
                        if (templateNode is null)
                        {
                            SelectedTemplate = null;
                            LoadEditor(draft, store.Find(key));
                        }
                    }
                }

                ErrorText = error;
                return false;
            }

            pending.Add(template!);
        }

        var changedSites = pending.Where(template => template.Kind == TemplateInfo.NfoLayoutKind)
            .Select(template => template.Site).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (changedSites.Count > 0)
        {
            foreach (var child in store.ForKind(TemplateInfo.NfoKind).Where(template =>
                         changedSites.Contains(template.Site) && !drafts.ContainsKey(template.Id) &&
                         NfoTemplateInheritance.UsesLayout(template.Body)))
            {
                if (!TryValidate(child, out _))
                {
                    ErrorText = child.Id + ": " + ErrorText;
                    return false;
                }
            }
        }

        try
        {
            foreach (var template in pending)
            {
                store.Save(template);
            }

            ResetEditorFromStore();
            StatusText = LocalizationService.Current.Get(GenDescKeys.Saved);
            return true;
        }
        catch (Exception exception) when (exception is TemplateStorageException or IOException or UnauthorizedAccessException)
        {
            ErrorText = exception.Message;
            return false;
        }
    }

    [RelayCommand]
    private void Reload()
    {
        store = GenDescTemplatePaths.LoadAndSeed(directory);
        ResetEditorFromStore();
    }

    private void ResetEditorFromStore()
    {
        var activeId = EditorId;
        var activeSiteLayout = IsEditingSiteLayout ? EditorSite : null;
        drafts.Clear();
        EditorId = string.Empty;
        editorBaseline = null;
        editorDraftKey = null;
        SelectedTemplate = null;
        StatusText = string.Empty;
        ErrorText = string.Empty;
        RefreshList(activeId);
        if (activeSiteLayout is not null)
        {
            SelectedTreeNode = TemplateTree.FirstOrDefault(node =>
                string.Equals(node.Site, activeSiteLayout, StringComparison.OrdinalIgnoreCase));
        }
    }

    public async Task ImportAsync(IGenDescFilePicker? picker)
    {
        if (picker is null)
        {
            ErrorText = LocalizationService.Current.Get(GenDescKeys.NoPicker);
            return;
        }

        var path = await picker.PickOpenAsync(LocalizationService.Current.Get(GenDescKeys.Import),
            TemplateFileType);
        if (path is null)
        {
            return;
        }

        try
        {
            var content = await File.ReadAllTextAsync(path);
            var template = TemplateInfo.Parse(content, Path.GetFileNameWithoutExtension(path), templateKind);
            CaptureDraft();
            SelectedTemplate = null;
            SelectedTreeNode = null;
            LoadEditor(template with { Kind = templateKind }, null);
            StatusText = LocalizationService.Current.Format(GenDescKeys.Imported, path);
            ErrorText = string.Empty;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or TemplateSyntaxException)
        {
            ErrorText = exception.Message;
        }
    }

    public async Task ExportAsync(IGenDescFilePicker? picker)
    {
        if (picker is null)
        {
            ErrorText = LocalizationService.Current.Get(GenDescKeys.NoPicker);
            return;
        }

        if (!TryBuild(out var template))
        {
            return;
        }

        var path = await picker.PickSaveAsync(LocalizationService.Current.Get(GenDescKeys.Export),
            template!.Id + ".tpl", TemplateFileType);
        if (path is null)
        {
            return;
        }

        try
        {
            await File.WriteAllTextAsync(path, template.ToFileContent());
            StatusText = LocalizationService.Current.Format(GenDescKeys.Exported, path);
            ErrorText = string.Empty;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ErrorText = exception.Message;
        }
    }

    private void RefreshList(string? selectId = null)
    {
        var wantedId = selectId ?? SelectedTemplate?.Id;
        Templates.Clear();
        foreach (var template in store.ForKind(templateKind))
        {
            Templates.Add(template);
        }

        foreach (var (key, draft) in drafts)
        {
            if (draft.Kind == templateKind && store.Find(key) is null)
            {
                Templates.Add(draft with { Id = key });
            }
        }

        var selected = Templates.FirstOrDefault(template =>
            string.Equals(template.Id, wantedId, StringComparison.OrdinalIgnoreCase)) ?? Templates.FirstOrDefault();
        TemplateTree = Templates
            .GroupBy(template => template.Site, StringComparer.OrdinalIgnoreCase)
            .Select(site => new GenDescTemplateTreeNode(site.Key, site.Key, null, null,
                site.GroupBy(template => template.Category, StringComparer.OrdinalIgnoreCase)
                    .Select(category => new GenDescTemplateTreeNode(
                        CategoryTitle(category.Key), site.Key, category.Key, null,
                        category.GroupBy(template => template.Language, StringComparer.OrdinalIgnoreCase)
                            .Select(BuildLanguageNode)
                            .OrderBy(node => node.Title, StringComparer.CurrentCultureIgnoreCase)
                            .ToArray(),
                        IsExpanded: string.Equals(site.Key, selected?.Site, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(category.Key, selected?.Category, StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(node => node.Title, StringComparer.CurrentCultureIgnoreCase)
                    .ToArray(), IsExpanded: string.Equals(site.Key, selected?.Site, StringComparison.OrdinalIgnoreCase),
                IsSiteLayout: IsNfoPage))
            .OrderByDescending(node => node.Site == TemplateInfo.DefaultSite)
            .ThenBy(node => node.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        SelectedTemplate = selected;
        SelectedTreeNode = FindTemplateNode(SelectedTemplate);

        if (store.LoadErrors.Count > 0)
        {
            ErrorText = LocalizationService.Current.Format(GenDescKeys.LoadErrors, store.LoadErrors.Count) +
                        " " + string.Join("; ", store.LoadErrors);
        }
    }

    private GenDescTemplateTreeNode? FindTemplateNode(TemplateInfo? template) =>
        template is null ? null : TemplateTree.SelectMany(site => site.Children)
            .SelectMany(category => category.Children)
            .SelectMany(language => language.Children.Count == 0 ? [language] : language.Children)
            .FirstOrDefault(node => node.Template == template);

    private GenDescTemplateTreeNode BuildLanguageNode(IGrouping<string, TemplateInfo> group)
    {
        var templates = group.ToArray();
        var language = group.Key;
        var site = templates[0].Site;
        var category = templates[0].Category;
        var title = LanguageNames.GetValueOrDefault(language, language);
        var flag = language.Split('-')[0] switch
        {
            "en" => "🇬🇧",
            "lt" => "🇱🇹",
            _ => "🌐"
        };
        if (templates.Length == 1 && store.Find(templates[0].Id) is not null)
        {
            return new GenDescTemplateTreeNode(title, site, category, language, [], templates[0], LanguageFlag: flag);
        }

        var variants = templates.Select(template =>
            new GenDescTemplateTreeNode(template.Id, site, category, language, [], template)).ToArray();
        return new GenDescTemplateTreeNode(title, site, category, language, variants, LanguageFlag: flag);
    }

    private static string CategoryTitle(string category)
    {
        var title = GenDescCategory.TitleFor(category);
        return category != TemplateInfo.GeneralCategory && title == GenDescCategory.TitleFor(TemplateInfo.GeneralCategory)
            ? category
            : title;
    }

    private TemplateInfo ReadEditor() => new(
        EditorId,
        IsEditingSiteLayout ? TemplateInfo.NfoLayoutKind : templateKind,
        EditorCategory,
        EditorLanguage,
        EditorSite,
        EditorVersion,
        EditorMime,
        EditorExtensions,
        EditorBody);

    private void CaptureDraft()
    {
        if (EditorId.Length == 0 && editorDraftKey is null)
        {
            return;
        }

        var draft = ReadEditor();
        var key = editorDraftKey ?? draft.Id;
        if (draft == editorBaseline)
        {
            drafts.Remove(key);
        }
        else
        {
            drafts[key] = draft;
        }
    }

    private bool TryBuild(out TemplateInfo? template) => TryValidate(ReadEditor(), out template);

    private TemplateInfo? FindSiteLayout(string site) =>
        drafts.Values.FirstOrDefault(draft => draft.Kind == TemplateInfo.NfoLayoutKind &&
            string.Equals(site, draft.Site, StringComparison.OrdinalIgnoreCase))
        ?? store.FindNfoLayout(site);

    private (string Source, bool PreserveLayout) GetRenderSource(TemplateInfo template)
    {
        if (template.Kind == TemplateInfo.NfoLayoutKind)
        {
            return (NfoTemplateInheritance.RenderBaseSource(template.Body), true);
        }

        if (template.IsNfo && NfoTemplateInheritance.UsesLayout(template.Body))
        {
            return (NfoTemplateInheritance.Compose(template.Body, FindSiteLayout(template.Site)?.Body, template.Site), true);
        }

        return (template.Body, false);
    }

    private bool TryValidate(TemplateInfo draft, out TemplateInfo? template)
    {
        template = null;
        ErrorText = string.Empty;
        var id = draft.Id.Trim().ToLowerInvariant();
        if (!IdPattern.IsMatch(id))
        {
            ErrorText = LocalizationService.Current.Get(GenDescKeys.InvalidId);
            return false;
        }

        if (string.IsNullOrWhiteSpace(draft.Body))
        {
            ErrorText = LocalizationService.Current.Get(GenDescKeys.EmptyBody);
            return false;
        }

        var mimeError = ValidateMimeTypes(draft.MimeTypes);
        if (mimeError is not null)
        {
            ErrorText = mimeError;
            return false;
        }

        var extensionError = ValidateExtensions(draft.Extensions);
        if (extensionError is not null)
        {
            ErrorText = extensionError;
            return false;
        }

        try
        {
            // Scriban reports unknown helpers at render time, so trial-render with empty facts to reject
            // them here instead of failing the first real generation or preview.
            var (source, preserveLayout) = GetRenderSource(draft);
            TemplateEngine.Compile(source).Render(new DescriptionFacts(), preserveLayout);
        }
        catch (TemplateSyntaxException exception)
        {
            ErrorText = exception.Message;
            return false;
        }

        template = new TemplateInfo(
            id,
            draft.Kind,
            string.IsNullOrWhiteSpace(draft.Category) ? TemplateInfo.GeneralCategory : draft.Category.Trim().ToLowerInvariant(),
            string.IsNullOrWhiteSpace(draft.Language) ? "en" : draft.Language.Trim().ToLowerInvariant(),
            string.IsNullOrWhiteSpace(draft.Site) ? TemplateInfo.DefaultSite : draft.Site.Trim().ToLowerInvariant(),
            string.IsNullOrWhiteSpace(draft.Version) ? "1" : draft.Version.Trim(),
            NormalizeTokens(draft.MimeTypes),
            NormalizeTokens(NormalizeExtensionDots(draft.Extensions)),
            draft.Body);
        return true;
    }

    private void UpdatePreview()
    {
        if (suppressPreview)
        {
            return;
        }

        try
        {
            var (source, preserveLayout) = GetRenderSource(ReadEditor());
            var rendered = TemplateEngine.Compile(source).Render(SampleFacts(), preserveLayout);
            if (IsNfoPage)
            {
                (PreviewText, IsNfoPreviewLimited) = NfoPreview.Format(rendered);
            }
            else
            {
                PreviewText = rendered;
            }
            PreviewError = string.Empty;
        }
        catch (TemplateSyntaxException exception)
        {
            PreviewText = string.Empty;
            IsNfoPreviewLimited = false;
            PreviewError = LocalizationService.Current.Format(GenDescKeys.PreviewFailed, exception.Message);
        }
    }

    private DescriptionFacts SampleFacts()
    {
        var facts = new DescriptionFacts();
        facts.Force("Name", "Example.Movie.2024.1080p.BluRay.x264-GROUP");
        facts.Force("Title", "Example Movie");
        facts.Force("Year", "2024");
        facts.Force("Genre", "Action|Drama");
        facts.Force("Runtime", "1h 58m");
        facts.Force("Director", "Jane Director");
        facts.Force("Cast", "Actor One|Actor Two");
        facts.Force("Rating", "7.8/10");
        facts.Force("Plot", "A short sample plot used to preview the template layout.");
        facts.Force("FileName", "Example.Movie.2024.1080p.BluRay.x264-GROUP.mkv");
        facts.Force("Extension", ".mkv");
        facts.Force("MimeType", "video/x-matroska");
        facts.Force("SizeBytes", "9126805504");
        facts.Force("Size", "8.5 GB");
        facts.Force("Category", string.IsNullOrWhiteSpace(EditorCategory) ? TemplateInfo.GeneralCategory : EditorCategory);
        facts.Force("CategoryTitle", GenDescCategory.TitleFor(EditorCategory));
        return facts;
    }

    private string UniqueId(string candidate)
    {
        var id = candidate;
        var suffix = 2;
        while (store.Find(id) is not null || drafts.ContainsKey(id) || Templates.Any(template =>
                   string.Equals(template.Id, id, StringComparison.OrdinalIgnoreCase)))
        {
            id = candidate + "-" + suffix++;
        }

        return id;
    }

    private static string NormalizeTokens(string value) => string.Join(' ', SplitTokens(value));

    private static string NormalizeExtensionDots(string value) => string.Join(' ', SplitTokens(value)
        .Select(token => token.StartsWith('.') ? token : "." + token));

    private static string[] SplitTokens(string value) =>
        value.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private string? ValidateMimeTypes(string value)
    {
        foreach (var mime in value.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (mime == "*/*" || mime.EndsWith("/*", StringComparison.Ordinal))
            {
                continue;
            }

            var parts = mime.Split('/');
            if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0)
            {
                return LocalizationService.Current.Get(GenDescKeys.InvalidMime) + " (" + mime + ")";
            }
        }

        return null;
    }

    private string? ValidateExtensions(string value)
    {
        foreach (var extension in value.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var normalized = extension.StartsWith('.') ? extension : "." + extension;
            if (normalized.Length < 2 || normalized.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                normalized.Contains('/') || normalized.Contains('\\'))
            {
                return LocalizationService.Current.Get(GenDescKeys.InvalidExtension) + " (" + extension + ")";
            }
        }

        return null;
    }
}
