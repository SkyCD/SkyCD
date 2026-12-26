namespace SkyCD.Plugin.Host.Catalog;

/// <summary>Badge metadata captured for an item immediately after a decoration reports support.</summary>
public sealed record AppliedCatalogItemDecoration(
    string EntryId,
    string? BadgeText,
    string? BadgeIcon,
    string? Tooltip,
    bool Attention);
