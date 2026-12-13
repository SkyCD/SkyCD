using Avalonia.Media;
using SkyCD.UI.Icons;

namespace SkyCD.UI.Dialogs;

/// <summary>Artwork displayed beside a message in a shared dialog.</summary>
public sealed class QuestionIcon
{
    private QuestionIcon(string emoji) => Emoji = emoji;

    public static QuestionIcon Information { get; } = FromEmoji("ℹ️");
    public static QuestionIcon Question { get; } = FromEmoji("❓");
    public static QuestionIcon Warning { get; } = FromEmoji("⚠️");
    public static QuestionIcon Error { get; } = FromEmoji("❌");

    private string Emoji { get; }

    /// <summary>Uses Twemoji artwork for a Unicode emoji sequence. An unknown sequence leaves the icon hidden.</summary>
    public static QuestionIcon FromEmoji(string emoji) => new(emoji);

    internal IImage? Load() => TwemojiImage.Find(Emoji);
}
