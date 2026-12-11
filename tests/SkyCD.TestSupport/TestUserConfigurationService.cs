using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Services;

namespace SkyCD.TestSupport;

public sealed class TestUserConfigurationService : IUserConfigurationService
{
    public static TestUserConfigurationService Instance { get; } = new();

    public Task OpenPageAsync(string pageId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}
