using SkyCD.Plugin.Feature.GenDesc.Rendering;
using System;
using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.Plugin.Feature.GenDesc.Localization;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Plugin.Feature.GenDesc.Cli;

/// <summary>Generates an .nfo file for a local file using the matching template.</summary>
[Command("nfo", Description = GenDescKeys.CatalogNamespace + ".message.cli_help.gen_desc_nfo.description")]
public sealed class GenDescNfoCommand : ICliPluginCapability, ISupportsJsonOutput
{
    private GenDescTranslation? translator;
    internal void InitializeTranslation(GenDescTranslation? value) => translator = value;
    public bool JsonOutput { get; set; }

    [DefaultCommand]
    public Task<int> Execute(
        string file,
        [Option("output", Description = GenDescKeys.CatalogNamespace + ".message.cli_help.gen_desc_nfo.output")]
        string? output = null,
        [Option("template", Description = GenDescKeys.CatalogNamespace + ".message.cli_help.gen_desc_nfo.template")]
        string? template = null,
        [Option("language", Description = GenDescKeys.CatalogNamespace + ".message.cli_help.gen_desc_nfo.language")]
        string? language = null,
        [Option("mime", Description = GenDescKeys.CatalogNamespace + ".message.cli_help.gen_desc_nfo.mime")]
        string? mime = null,
        [Option("fact", Description = GenDescKeys.CatalogNamespace + ".message.cli_help.gen_desc_nfo.fact")]
        string[]? facts = null,
        [Option("force", Description = GenDescKeys.CatalogNamespace + ".message.cli_help.gen_desc_nfo.force")]
        bool force = false) =>
        new GenDescCliOperations(translator).GenerateNfoAsync(file, output, template, language, mime, facts, force,
            JsonOutput, Console.Out, Console.Error);
}
