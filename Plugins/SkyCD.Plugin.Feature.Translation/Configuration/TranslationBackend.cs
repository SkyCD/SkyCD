using System;
using System.Collections.Generic;
using System.Linq;
using IconPacks.Avalonia.Lucide;

namespace SkyCD.Plugin.Feature.Translation.Configuration;

internal sealed record TranslationBackend(string Id, string Name, PackIconLucideKind Icon, string Setup,
    string? ApiKeySetting = null)
{
    public const string Setting = "backend";
    public const string RegionSetting = "azure.region";
    public const string AiPrefix = "ai:";

    public static IReadOnlyList<TranslationBackend> All { get; } =
    [
        new("google", "Google Cloud Translation", PackIconLucideKind.Cloud,
            "Google applies its free monthly allowance and paid usage to the same Cloud project.", "google.apiKey"),
        new("deepl-free", "DeepL API Free", PackIconLucideKind.Languages, "Use a DeepL API Free key.", "deepl-free.apiKey"),
        new("deepl-pro", "DeepL API Pro", PackIconLucideKind.Languages, "Use a DeepL API Pro key.", "deepl-pro.apiKey"),
        new("azure", "Microsoft Translator", PackIconLucideKind.LayoutGrid,
            "Use a Translator resource key. Enter the region if required by your resource.", "azure.apiKey")
    ];

    public static TranslationBackend FromSettings(IReadOnlyDictionary<string, string?> settings) =>
        settings.GetValueOrDefault(Setting) is { } id && id.StartsWith(AiPrefix, StringComparison.Ordinal)
            ? new(id, "Unavailable AI backend", PackIconLucideKind.Bot, "Enable and configure this model or ACP agent in Plugins.")
            : All.FirstOrDefault(backend => backend.Id == settings.GetValueOrDefault(Setting)) ?? All[0];
}
