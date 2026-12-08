using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.Translation.Contracts;
using SkyCD.Plugin.Feature.GenDesc.Exceptions;
using SkyCD.Plugin.Feature.GenDesc.Localization;
using SkyCD.Plugin.Feature.GenDesc.Models;
using SkyCD.Plugin.Feature.GenDesc.Parsing;
using SkyCD.Plugin.Feature.GenDesc.Rendering;
using SkyCD.Plugin.Feature.GenDesc.ViewModels;
using SkyCD.Plugin.Feature.GenDesc.Views;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Provisioning;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.GenDesc;

/// <summary>
/// Generates .nfo files and torrent-site descriptions from editable templates. The two File-menu commands are
/// enabled only for one selected local file; facts come from the host's catalog entry and metadata cache. The
/// template editors live in the Options dialog as two pages, one per output kind.
/// </summary>
public sealed class GenDescPlugin(IHostDialogService dialogService, ITranslationProvider? translations = null) :
    IMenuPluginCapability, IDescriptionEntryFactsConsumer,
    ILocalizationPluginCapability, IRequiredPluginConsumer, ITranslationRegistryConsumer
{
    private readonly ITranslationProvider text = translations ?? new ScopedTranslationProvider(GenDescKeys.Text);

    private readonly IHostDialogService dialogs =
        dialogService ?? throw new ArgumentNullException(nameof(dialogService));

    private const string NfoCommandId = "skycd.gendesc.nfo";
    private const string DescriptionCommandId = "skycd.gendesc.description";
    private const string FileMenuLocation = "File";

    private IDescriptionEntryFactsApi? entryFacts;
    private static readonly EmbeddedTranslationCatalog Catalogs =
        new(typeof(GenDescPlugin).Assembly, "SkyCD.Plugin.Feature.GenDesc.Translations.");

    private ITranslator? translator;

    internal const string TranslationProviderId = "skycd.translation";

    string IRequiredPluginConsumer.ProviderId => TranslationProviderId;

    void IRequiredPluginConsumer.InitializeRequiredPlugin(IPluginServiceContainer? provider) =>
        translator = provider?.GetService<ITranslator>();

    /// <summary>Overrides the user template directory in tests; production uses the shared default.</summary>
    internal string? TemplateDirectory { get; set; }

    /// <inheritdoc />
    public void InitializeDescriptionEntryFacts(IDescriptionEntryFactsApi entryFacts) =>
        this.entryFacts = entryFacts ?? throw new ArgumentNullException(nameof(entryFacts));

    /// <inheritdoc />
    public IReadOnlyCollection<MenuContribution> GetMenuContributions() =>
    [
        new(NfoCommandId, text.Get(GenDescKeys.GenerateNfo), FileMenuLocation, 10, true),
        new(DescriptionCommandId, text.Get(GenDescKeys.GenerateDescription),
            FileMenuLocation, 20, true)
    ];

    /// <inheritdoc />
    public async Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!string.Equals(commandId, NfoCommandId, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(commandId, DescriptionCommandId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var entryId = context.Properties is not null &&
                      context.Properties.TryGetValue("EntryId", out var selectedId) &&
                      !string.IsNullOrWhiteSpace(selectedId)
            ? selectedId
            : null;
        if (entryId is null)
        {
            await NotifyAsync(context, text.Get(GenDescKeys.NoSelection), cancellationToken);
            return;
        }

        if (entryFacts is null)
        {
            await NotifyAsync(context, text.Get(GenDescKeys.HostUnavailable), cancellationToken);
            return;
        }

        var entry = await entryFacts.GetEntryFactsAsync(entryId, cancellationToken);
        if (entry is null)
        {
            await NotifyAsync(context, text.Get(GenDescKeys.FileUnavailable), cancellationToken);
            return;
        }

        var kind = string.Equals(commandId, NfoCommandId, StringComparison.OrdinalIgnoreCase)
            ? TemplateInfo.NfoKind
            : TemplateInfo.DescriptionKind;
        GenDescResult result;
        try
        {
            var renderer = new GenDescRenderer(GenDescTemplatePaths.LoadAndSeed(TemplateDirectory), translator);
            result = await renderer.RenderAsync(entry, kind, null, null, cancellationToken);
        }
        catch (Exception exception) when (exception is GenDescGenerationException or TemplateSyntaxException
                                              or IOException or UnauthorizedAccessException)
        {
            await NotifyAsync(context, text.Format(GenDescKeys.GenerationFailed,
                exception.Message), cancellationToken);
            return;
        }

        if (kind == TemplateInfo.NfoKind)
        {
            await SaveNfoAsync(context, entry, result, cancellationToken);
        }
        else
        {
            await ShowDescriptionAsync(entry, result);
        }
    }

    /// <inheritdoc />
    public void InitializeTranslationRegistry(ITranslationRegistry registry) =>
        registry.RegisterCatalog(Catalogs);

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> GetTranslations() => Catalogs.GetTranslations();

    private async Task SaveNfoAsync(MenuCommandContext context, DescriptionEntryFacts entry, GenDescResult result,
        CancellationToken cancellationToken)
    {
        var title = text.Get(GenDescKeys.SaveNfoTitle) + " - " + entry.FileName;
        var suggestedName = Path.GetFileNameWithoutExtension(entry.FileName) + ".nfo";
        var viewModel = new NfoSaveDialogViewModel(title, suggestedName, result.Text,
            path => NotifyAsync(context, text.Format(GenDescKeys.NfoSaved, path),
                cancellationToken));
        await dialogs.ShowAsync(title, 520, 240,
            close => new NfoSaveDialogView(viewModel, () => close(QuestionResult.Cancel)));
    }

    private async Task ShowDescriptionAsync(DescriptionEntryFacts entry, GenDescResult result)
    {
        var title = text.Get(GenDescKeys.DescriptionTitle) + " - " + entry.FileName;
        await dialogs.ShowAsync(title, 640, 520,
            close => new DescriptionDialogView(title, result.Text, () => close(QuestionResult.Cancel)));
    }

    private static Task NotifyAsync(MenuCommandContext context, string message, CancellationToken cancellationToken) =>
        context.HostApi?.NotifyAsync(message, cancellationToken) ?? Task.CompletedTask;
}
