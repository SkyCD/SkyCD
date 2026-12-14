using System.Collections.Generic;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Metadata.Ai.Models;

internal sealed record DescriptionSettings(string? ServiceId, string Language, string Prompt,
    bool AllowMetadataOnly, DescriptionContextOptions Context)
{
    internal static DescriptionSettings From(IReadOnlyDictionary<string, string?> settings) => new(
        settings.GetValueOrDefault("service"),
        ReadText(settings, "language", "English"),
        ReadText(settings, "prompt", "Write a concise, factual description of the catalog entry."),
        ReadFlag(settings, "allow-metadata-only"),
        new DescriptionContextOptions(
            Filename: ReadFlag(settings, "filename", true),
            Metadata: ReadFlag(settings, "metadata"),
            Text: ReadFlag(settings, "text"),
            Images: ReadFlag(settings, "images"),
            Audio: ReadFlag(settings, "audio"),
            MaxArtifactBytes: 4 * 1024 * 1024));

    private static bool ReadFlag(IReadOnlyDictionary<string, string?> settings, string key, bool fallback = false) =>
        bool.TryParse(settings.GetValueOrDefault(key), out var value) ? value : fallback;

    private static string ReadText(IReadOnlyDictionary<string, string?> settings, string key, string fallback) =>
        settings.GetValueOrDefault(key) is { } value && !string.IsNullOrWhiteSpace(value) ? value.Trim() : fallback;
}
