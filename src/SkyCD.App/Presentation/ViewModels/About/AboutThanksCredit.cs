namespace SkyCD.Presentation.ViewModels;

/// <summary>One credit card on the About dialog "Thanks!" tab.</summary>
public sealed record AboutThanksCredit(
    string Name,
    string? Url,
    string Glyph,
    string DescriptionKey,
    string Description)
{
    public bool HasUrl => Url is { Length: > 0 };

    public bool HasNoUrl => !HasUrl;
}
