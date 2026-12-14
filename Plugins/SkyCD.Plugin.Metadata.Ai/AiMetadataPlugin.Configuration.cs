using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.Ai.Views;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.ArtificialIntelligence;
using SkyCD.SDK.Localization;

namespace SkyCD.Plugin.Metadata.Ai;

public sealed partial class AiMetadataPlugin : IPluginConfigurationCapability
{
    private const string ConfigurationId = "ai-media-descriptions";
    private static readonly EmbeddedTranslationCatalog Catalog = new(typeof(AiMetadataPlugin).Assembly,
        "SkyCD.Plugin.Metadata.Ai.Translations.");
    private readonly ITranslationProvider? translations;

    public AiMetadataPlugin(IArtifactIntelligentServicesProvider services, ITranslationProvider? translations = null,
        ITranslationRegistry? registry = null)
    {
        this.services = services ?? throw new ArgumentNullException(nameof(services));
        this.translations = translations;
        registry?.RegisterCatalog(Catalog);
    }

    private string Translate(string key) =>
        translations?.Get(key) ?? key;

    public IReadOnlyList<PluginConfigurationDescriptor> Configurations =>
        [new(ConfigurationId, Translate("window.options.title"))];

    public Task<PluginConfigurationPage> CreatePageAsync(PluginConfigurationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var available = services.AvailableAIServiceProviders
            .Select(service => new ServiceChoice(service.Id, $"{service.Name} ({Translate("window.options.location")} · {service.ProcessingLocation})"))
            .Prepend(new ServiceChoice(string.Empty, Translate("window.options.no_service")))
            .ToArray();
        var draft = new Dictionary<string, string?>(request.CurrentSettings, StringComparer.OrdinalIgnoreCase);
        DescriptionSettingsView? view = null;
        return Task.FromResult(new PluginConfigurationPage(
            () => view = new DescriptionSettingsView(available, draft, Translate),
            token =>
            {
                token.ThrowIfCancellationRequested();
                view?.Update(draft);
                return Task.FromResult(new PluginConfigurationResult { Success = true, Settings = draft });
            }));
    }
}
