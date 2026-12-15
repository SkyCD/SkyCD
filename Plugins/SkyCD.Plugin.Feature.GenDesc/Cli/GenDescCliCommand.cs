using System.Collections.Generic;
using CommandDotNet;
using SkyCD.Plugin.Feature.GenDesc.Rendering;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Localization;
using SkyCD.Plugin.Feature.GenDesc.Localization;
using SkyCD.Plugin.Feature.Translation.Contracts;
using SkyCD.SDK.Capabilities.Cli;
using SkyCD.SDK.Capabilities.Provisioning;

namespace SkyCD.Plugin.Feature.GenDesc.Cli;

/// <summary>Groups the <c>gendesc</c> commands: <c>gendesc nfo</c> and <c>gendesc description</c>.</summary>
[Command("gendesc",
    Description = GenDescKeys.CatalogNamespace + ".message.cli_help.gen_desc_cli.description")]
public sealed class GenDescCliCommand(ITranslationService? translationService = null) : ICliPluginCapability,
    IRequiredPluginConsumer, IPluginSettingsConsumer
{
    [Subcommand] public GenDescNfoCommand Nfo { get; } = new();

    [Subcommand] public GenDescDescriptionCommand Description { get; } = new();

    private ITranslator? legacyTranslator;
    private ITranslator? configuredTranslator;

    public void ApplySettings(IReadOnlyDictionary<string, string?> settings)
    {
        configuredTranslator = translationService is not null &&
            settings.GetValueOrDefault(GenDescAutomaticTranslator.Setting) is { Length: > 0 } id
            ? new GenDescAutomaticTranslator(translationService, id)
            : null;
        UpdateTranslation();
    }

    string IRequiredPluginConsumer.ProviderId => GenDescPlugin.TranslationProviderId;

    void IRequiredPluginConsumer.InitializeRequiredPlugin(IPluginServiceContainer? provider)
    {
        legacyTranslator = provider?.GetService<ITranslator>();
        UpdateTranslation();
    }

    private void UpdateTranslation()
    {
        var translator = configuredTranslator ?? legacyTranslator;
        Nfo.InitializeTranslation(translator);
        Description.InitializeTranslation(translator);
    }
}
