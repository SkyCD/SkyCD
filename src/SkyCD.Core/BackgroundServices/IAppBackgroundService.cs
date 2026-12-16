using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Core.BackgroundServices;

/// <summary>
/// An in-process service with an explicit lifecycle that is drained on application shutdown.
/// </summary>
public interface IAppBackgroundService
{
    /// <summary>
    /// Starts the service on attachment. Host startup attaches its initial services on a background context.
    /// </summary>
    Task StartAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Stops the service on detachment. Shutdown detaches workers in reverse attachment order
    /// with a bounded total drain timeout.
    /// </summary>
    Task StopAsync(CancellationToken cancellationToken);
}
