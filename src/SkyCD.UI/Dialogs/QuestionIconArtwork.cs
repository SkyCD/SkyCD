using System;
using Avalonia.Media;
using SkyCD.Lookup.Twemoji;
using SkyCD.Lookup.Twemoji.Avalonia;

namespace SkyCD.UI.Dialogs;

internal static class QuestionIconArtwork
{
    internal static IImage? Load(QuestionIcon icon) => icon switch
    {
        QuestionIcon.None => null,
        QuestionIcon.Information => Load("ℹ️"),
        QuestionIcon.Question => Load("❓"),
        QuestionIcon.Warning => Load("⚠️"),
        QuestionIcon.Error => Load("❌"),
        _ => throw new ArgumentOutOfRangeException(nameof(icon))
    };

    internal static IImage? Load(string emoji) =>
        TwemojiAssetCatalog.FindByEmoji(emoji) is { } icon ? ArtworkRenderer.Render(icon) : null;
}
