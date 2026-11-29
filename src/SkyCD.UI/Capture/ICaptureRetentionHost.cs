using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.UI.Capture;

public interface ICaptureRetentionHost
{
    Task RemoveExpiredCaptureAsync(string sourceId, string folder, string? parentId, string path,
        CancellationToken cancellationToken);
}
