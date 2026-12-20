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

    public virtual IReadOnlyList<IDetailsColumn> AvailableDetailsColumns => [];

    public IDisposable ShowStatusMessage(string text) => NoOpProgress.Instance;

    public IStatusBarProgress ShowStatusProgressBar(double? maximum = null, string? text = null) => NoOpProgress.Instance;

    public virtual IReadOnlyDictionary<string, SkyCD.SDK.Capabilities.Configuration.IPluginConfigurationPage> AvailableConfigurationPages { get; } =
        new Dictionary<string, SkyCD.SDK.Capabilities.Configuration.IPluginConfigurationPage>();

    private sealed class NoOpProgress : IStatusBarProgress
    {
        public static NoOpProgress Instance { get; } = new();
        public void Report(double value) { }
        public void Dispose() { }
    }
}
