using System;
using System.Collections.Generic;
using System.Linq;

namespace SkyCD.Plugin.Feature.Translation.Configuration;

internal sealed record TranslationBackend(string Id, string Name, string KeyVariable, string Setup)
{
    public const string Setting = "backend";
    public const string AiPrefix = "ai:";

    public static IReadOnlyList<TranslationBackend> All { get; } =
    [
        new("google", "Google Cloud Translation", "SKYCD_GOOGLE_TRANSLATION_API_KEY",
            "Google applies its free monthly allowance and paid usage to the same Cloud project."),
        new("deepl-free", "DeepL API Free", "SKYCD_DEEPL_API_KEY", "Use a DeepL API Free key."),
        new("deepl-pro", "DeepL API Pro", "SKYCD_DEEPL_API_KEY", "Use a DeepL API Pro key."),
        new("azure", "Microsoft Translator", "SKYCD_AZURE_TRANSLATOR_API_KEY",
            "Use a Translator resource key. For regional resources, set SKYCD_AZURE_TRANSLATOR_REGION.")
    ];

    public static TranslationBackend FromSettings(IReadOnlyDictionary<string, string?> settings) =>
        settings.GetValueOrDefault(Setting) is { } id && id.StartsWith(AiPrefix, StringComparison.Ordinal)
            ? new(id, "Unavailable AI backend", "", "Enable and configure this model or ACP agent in Plugins.")
            : All.FirstOrDefault(backend => backend.Id == settings.GetValueOrDefault(Setting)) ?? All[0];

    public override string ToString() => Name;
}
