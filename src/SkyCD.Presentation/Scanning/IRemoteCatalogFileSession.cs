using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Presentation.Scanning;

/// <summary>A connected source that can transfer file contents as well as list directories.</summary>
public interface IRemoteCatalogFileSession : IRemoteCatalogSession
{
    /// <summary>Copies an absolute source path to a caller-owned writable stream.</summary>
    Task CopyFileToAsync(string path, Stream destination, CancellationToken cancellationToken);
}
