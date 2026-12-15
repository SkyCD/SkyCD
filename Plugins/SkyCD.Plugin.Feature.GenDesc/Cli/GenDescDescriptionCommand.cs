using SkyCD.Plugin.Feature.GenDesc.Rendering;
using System;
using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.Plugin.Feature.GenDesc.Localization;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Plugin.Feature.GenDesc.Cli;

/// <summary>Prints the torrent-site description generated for a local file.</summary>
[Command("description", Description = GenDescKeys.CatalogNamespace + ".message.cli_help.gen_desc_description.description")]
public sealed class GenDescDescriptionCommand : ICliPluginCapability, ISupportsJsonOutput
{
    private GenDescTranslation? translator;
    internal void InitializeTranslation(GenDescTranslation? value) => translator = value;
    public bool JsonOutput { get; set; }

    [DefaultCommand]
    public Task<int> Execute(
        string file,
        [Option("template", Description = GenDescKeys.CatalogNamespace + ".message.cli_help.gen_desc_description.template")]
        string? template = null,
        [Option("language", Description = GenDescKeys.CatalogNamespace + ".message.cli_help.gen_desc_description.language")]
        string? language = null,
        [Option("mime", Description = GenDescKeys.CatalogNamespace + ".message.cli_help.gen_desc_description.mime")]
        string? mime = null,
        [Option("fact", Description = GenDescKeys.CatalogNamespace + ".message.cli_help.gen_desc_description.fact")]
        string[]? facts = null) =>
        new GenDescCliOperations(translator).GenerateDescriptionAsync(file, template, language, mime, facts,
            JsonOutput, Console.Out, Console.Error);
}
