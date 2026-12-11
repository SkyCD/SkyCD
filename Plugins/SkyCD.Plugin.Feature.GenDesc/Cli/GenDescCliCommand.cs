using CommandDotNet;
using SkyCD.Plugin.Feature.Translation.Contracts;
using SkyCD.SDK.Capabilities.Cli;
using SkyCD.SDK.Capabilities.Provisioning;

namespace SkyCD.Plugin.Feature.GenDesc.Cli;

/// <summary>Groups the <c>gendesc</c> commands: <c>gendesc nfo</c> and <c>gendesc description</c>.</summary>
[Command("gendesc",
    Description = "Generate .nfo files and torrent-site descriptions from GenDesc templates.")]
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
