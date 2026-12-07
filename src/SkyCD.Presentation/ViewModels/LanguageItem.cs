namespace SkyCD.Presentation.ViewModels;

/// <summary>
/// Represents a language option with display name and flag emoji.
/// </summary>
public sealed record LanguageItem(string Name, string Flag)
{
    public string CultureCode { get; init; } = string.Empty;

    /// <summary>
    /// Gets the display text combining flag and language name.
    /// </summary>
    public string DisplayText => $"{Flag} {Name}";
}
