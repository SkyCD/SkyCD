using SkyCD.SDK.Services;
using System.Collections.Generic;
using CommandDotNet;
using SkyCD.Plugin.Feature.GenDesc.Rendering;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Localization;
using SkyCD.Plugin.Feature.GenDesc.Localization;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Plugin.Feature.GenDesc.Cli;

/// <summary>Groups the <c>gendesc</c> commands: <c>gendesc nfo</c> and <c>gendesc description</c>.</summary>
[Command("gendesc",
    Description = GenDescKeys.CatalogNamespace + ".message.cli_help.gen_desc_cli.description")]
public sealed class GenDescCliCommand(ITranslationService? translationService = null) : ICliPluginCapability,
    IPluginSettingsConsumer
{
    [Subcommand] public GenDescNfoCommand Nfo { get; } = new();

    [Subcommand] public GenDescDescriptionCommand Description { get; } = new();

    public void ApplySettings(IReadOnlyDictionary<string, string?> settings)
    {
        GenDescTranslation? translator = translationService is not null &&
            settings.GetValueOrDefault(GenDescAutomaticTranslator.Setting) is { Length: > 0 } id
            ? new GenDescAutomaticTranslator(translationService, id).TranslateAsync
            : null;
        Nfo.InitializeTranslation(translator);
        Description.InitializeTranslation(translator);
    }
}
