using CommandDotNet;
using SkyCD.Plugin.Feature.GenDesc.Localization;
using SkyCD.Plugin.Feature.Translation.Contracts;
using SkyCD.SDK.Capabilities.Cli;
using SkyCD.SDK.Capabilities.Provisioning;

namespace SkyCD.Plugin.Feature.GenDesc.Cli;

/// <summary>Groups the <c>gendesc</c> commands: <c>gendesc nfo</c> and <c>gendesc description</c>.</summary>
[Command("gendesc",
    Description = GenDescKeys.CatalogNamespace + ".message.cli_help.gen_desc_cli.description")]
public sealed class GenDescCliCommand : ICliPluginCapability, IRequiredPluginConsumer
{
    [Subcommand] public GenDescNfoCommand Nfo { get; } = new();

    [Subcommand] public GenDescDescriptionCommand Description { get; } = new();

    string IRequiredPluginConsumer.ProviderId => GenDescPlugin.TranslationProviderId;

    void IRequiredPluginConsumer.InitializeRequiredPlugin(IPluginServiceContainer? provider)
    {
        var translator = provider?.GetService<ITranslator>();
        Nfo.InitializeTranslation(translator);
        Description.InitializeTranslation(translator);
    }
}
