using System;
using SkyCD.Documents;

namespace SkyCD.Presentation.ViewModels;

public sealed record CatalogFindResult(CatalogDocument Document, string FullPath, string Context)
{
    internal static CatalogFindResult FromPath(CatalogDocument document, string fullPath)
    {
        var separator = fullPath.LastIndexOf(" / ", StringComparison.Ordinal);
        var context = separator < 0 ? fullPath : fullPath[..separator];
        return new CatalogFindResult(document, fullPath, context);
    }

    /// <summary>
    /// Label of the contributed field that produced the match, or null when the catalog path matched.
    /// </summary>
    public string? MatchedField { get; init; }

    /// <summary>Drives visibility of the matched-field column without a converter.</summary>
    public bool HasMatchedField => !string.IsNullOrEmpty(MatchedField);
}
