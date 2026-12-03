using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Plugin.Host.Catalog;

/// <summary>Optional first-party save-host extension for publishing staged Split parts with elevation.</summary>
public interface IElevatedSplitPublication
{
    Task<(int PublishedCount, bool CleanupFailed)> PublishSplitElevatedAsync(string stagingFolder,
        string destinationFolder, IReadOnlyList<string> fileNames, CancellationToken cancellationToken);
}
