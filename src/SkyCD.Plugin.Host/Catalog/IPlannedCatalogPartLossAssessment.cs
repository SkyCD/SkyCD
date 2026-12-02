using System.Collections.Generic;
using System.Threading;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;

namespace SkyCD.Plugin.Host.Catalog;

/// <summary>Optional first-party save-host extension for losses that depend on the final part boundaries.</summary>
public interface IPlannedCatalogPartLossAssessment
{
    IReadOnlyList<FileFormatDataLossItem> AssessPlannedPartLosses(string formatId,
        IReadOnlyList<IReadOnlyList<CatalogEntry>> parts, CancellationToken cancellationToken);

    /// <summary>Uses the run snapshot for path losses and identifies whether size losses are authoritative.</summary>
    (bool HasExactSizes, IReadOnlyList<FileFormatDataLossItem> Losses)? AssessPlannedPartLossesWithExactSizes(string formatId,
        IReadOnlyList<IReadOnlyList<CatalogEntry>> parts, IReadOnlyList<FileFormatDataLossItem> catalogScopeItems,
        CancellationToken cancellationToken) => null;
}
