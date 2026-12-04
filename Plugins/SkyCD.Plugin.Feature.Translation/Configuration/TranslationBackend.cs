using System;
using System.Collections.Generic;
using System.Linq;
using IconPacks.Avalonia.Lucide;

namespace SkyCD.Plugin.Feature.Translation.Configuration;

internal sealed record TranslationBackend(string Id, string Name, PackIconLucideKind Icon, string Setup,
    string? ApiKeySetting = null, string? SetupKey = null, string? NameKey = null)
{
    public const string Setting = "backend";
    public const string RegionSetting = "azure.region";
    public const string AiPrefix = "ai:";
    public const string GoogleWebId = "google-web";

    public static IReadOnlyList<TranslationBackend> All { get; } =
    [
        new("google", "Google Cloud Translation", PackIconLucideKind.Cloud,
            "", "google.apiKey", TranslationSettingsText.GoogleSetup),
        new(GoogleWebId, "Google Translate (unofficial, no key)", PackIconLucideKind.Globe,
            "", SetupKey: TranslationSettingsText.GoogleWebSetup),
        new("deepl-free", "DeepL API Free", PackIconLucideKind.Languages, "", "deepl-free.apiKey",
            TranslationSettingsText.DeepLFreeSetup),
        new("deepl-pro", "DeepL API Pro", PackIconLucideKind.Languages, "", "deepl-pro.apiKey",
            TranslationSettingsText.DeepLProSetup),
        new("azure", "Microsoft Translator", PackIconLucideKind.LayoutGrid,
            "", "azure.apiKey", TranslationSettingsText.AzureSetup)
    ];

    public static TranslationBackend FromSettings(IReadOnlyDictionary<string, string?> settings) =>
        settings.GetValueOrDefault(Setting) is { } id && id.StartsWith(AiPrefix, StringComparison.Ordinal)
            ? new(id, "", PackIconLucideKind.Bot, "", SetupKey: TranslationSettingsText.UnavailableAiSetup,
                NameKey: TranslationSettingsText.UnavailableAi)
            : All.FirstOrDefault(backend => backend.Id == settings.GetValueOrDefault(Setting)) ?? All[0];
}
