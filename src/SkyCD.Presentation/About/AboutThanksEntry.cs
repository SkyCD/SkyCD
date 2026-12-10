namespace SkyCD.Presentation.About;

/// <summary>One raw credit from the About dialog "Thanks!" YAML catalog.</summary>
public sealed record AboutThanksEntry(string Name, string? Url, string Glyph, string DescriptionKey);
