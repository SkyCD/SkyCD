using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.UI.Capture;

/// <summary>Lets a source factory retain the catalog placement selected by the host.</summary>
public interface ICaptureCatalogPlacement
{
    public const string ParentIdProperty = "SkyCD.Capture.CatalogParentId";
    public const string SourceIdProperty = "SkyCD.Capture.SourceId";
    public const string TemporaryPathProperty = "SkyCD.SourceFactory.TemporaryPath";

    Task<SourceConfiguration> AddSourceAsync(SourceDraft draft, string? catalogParentId,
        CancellationToken cancellationToken);
}
