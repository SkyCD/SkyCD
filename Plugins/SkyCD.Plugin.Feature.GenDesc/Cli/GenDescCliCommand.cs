using CommandDotNet;
using SkyCD.Plugin.Feature.Translation.Provisioning;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Plugin.Feature.GenDesc.Cli;

/// <summary>Groups the <c>gendesc</c> commands: <c>gendesc nfo</c> and <c>gendesc description</c>.</summary>
[Command("gendesc",
    Description = "Generate .nfo files and torrent-site descriptions from GenDesc templates.")]
public sealed class GenDescCliCommand : ICliPluginCapability, ITranslationConsumer
{
    [Subcommand] public GenDescNfoCommand Nfo { get; } = new();

    [Subcommand] public GenDescDescriptionCommand Description { get; } = new();

    void ITranslationConsumer.InitializeTranslation(ITranslator translator)
    {
        ((ITranslationConsumer)Nfo).InitializeTranslation(translator);
        ((ITranslationConsumer)Description).InitializeTranslation(translator);
    }
}
