namespace SkyCD.UI.Controls.Inputs;

/// <summary>An option's display label, bound value, and optional group heading.</summary>
public sealed record SelectOption(string Label, object? Value, string? Group = null);
