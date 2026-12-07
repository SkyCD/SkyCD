using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Resources;
using System.Text.Json;
using IconifyBundle;

namespace SkyCD.App.Icons;

internal static class TwemojiAssetCatalog
{
    private const string CharacterResource = "SkyCD.App.TwemojiCharacters.json";

    private static readonly Lazy<IReadOnlyDictionary<string, string>> Characters = new(LoadCharacters);
    private static readonly Lazy<IReadOnlyDictionary<string, Icon>> Artwork = new(LoadArtwork);

    internal static Icon? FindByEmoji(string emoji)
    {
        var key = ToCharacterKey(emoji);
        if (!Characters.Value.TryGetValue(key, out var name))
        {
            // The upstream map commonly omits the emoji presentation selector.
            key = ToCharacterKey(emoji.Replace("\uFE0F", "", StringComparison.Ordinal));
            if (!Characters.Value.TryGetValue(key, out name))
            {
                return null;
            }
        }

        return FindByName(name);
    }

    internal static Icon? FindByName(string name) => Artwork.Value.GetValueOrDefault(name);

    private static string ToCharacterKey(string emoji) => string.Join('-',
        emoji.EnumerateRunes().Select(rune => rune.Value.ToString("x", CultureInfo.InvariantCulture)));

    private static Dictionary<string, string> LoadCharacters()
    {
        using var stream = typeof(TwemojiAssetCatalog).Assembly.GetManifestResourceStream(CharacterResource)
            ?? throw new MissingManifestResourceException(CharacterResource);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidDataException(CharacterResource);
    }

    private static Dictionary<string, Icon> LoadArtwork() =>
        IconifyJson.ReadPack(typeof(Twemoji)).Icons.ToDictionary(icon => icon.Name, StringComparer.Ordinal);
}
