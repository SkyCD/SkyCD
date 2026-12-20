using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Services;

namespace SkyCD.TestSupport;

public class TestUserInterfaceService : IUserInterfaceService
{
    public static TestUserInterfaceService Instance { get; } = new();

    public virtual IReadOnlyList<IDetailsColumn> SearchFields => [];

    public IDisposable ShowMessage(string text) => NoOpProgress.Instance;

    public IStatusBarProgress ShowProgress(double? maximum = null, string? text = null) => NoOpProgress.Instance;

    public virtual Task OpenPageAsync(string pageId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    private sealed class NoOpProgress : IStatusBarProgress
    {
        public static NoOpProgress Instance { get; } = new();
        public void Report(double value) { }
        public void Dispose() { }
    }
}
