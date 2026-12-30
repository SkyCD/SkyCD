using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.FileFormats.DataLoss;

namespace SkyCD.Presentation.Catalog;

internal sealed record CatalogWritePlan(string FormatId, ICatalog Assessment, ICatalog Output,
    FileFormatDataLossCollection ScopeLoss, Action? VerifySource = null)
{
    public Task<FileFormatDataLossCollection> AssessAsync(FileFormatManager formats, string fileName,
        CancellationToken cancellationToken) =>
        formats.AssessDataLossAsync(FormatId, fileName, Assessment, ScopeLoss, cancellationToken,
            requireSuccessfulAssessment: true);
}
