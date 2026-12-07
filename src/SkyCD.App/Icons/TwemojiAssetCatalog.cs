using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Resources;
using System.Text;
using System.Text.Json;
using IconifyBundle;

namespace SkyCD.App.Icons;

internal static class TwemojiAssetCatalog
{
    private const string CharacterResource = "SkyCD.App.TwemojiCharacters.json";
    // The pinned IconifyBundle package embeds its unmaterialised artwork in this resource.
    private const string ArtworkResource = "IconifyBundle.icondata";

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

    private static Dictionary<string, Icon> LoadArtwork()
    {
        using var stream = typeof(Twemoji).Assembly.GetManifestResourceStream(ArtworkResource)
            ?? throw new MissingManifestResourceException(ArtworkResource);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var icons = new Dictionary<string, Icon>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split('\t', 4);
            if (fields.Length == 4 &&
                int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var width) &&
                int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var height))
            {
                icons[fields[0]] = new Icon("twemoji", fields[0], fields[3], width, height);
            }
        }

        return icons;
    }
}
