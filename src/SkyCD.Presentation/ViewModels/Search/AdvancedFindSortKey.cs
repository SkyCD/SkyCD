namespace SkyCD.Presentation.ViewModels;

/// <summary>Sort order for advanced-find results. Comparisons use stored values, never display strings.</summary>
public enum AdvancedFindSortKey
{
    FullPath,
    Name,
    Size,
    Type,
    Status
}
