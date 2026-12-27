using System;
using System.Collections.Generic;
using System.IO;
using NuGet.Versioning;
using SkyCD.Documents.Repository;
using SkyCD.Runtime.PluginMarketplace.Installation;

namespace SkyCD.Core.Plugins.Installation;

internal sealed class AppPluginInstallRootSource(AppOptionsDocumentRepository options) : IPluginInstallRootSource
{
    public string DefaultInstallRoot => Path.Combine(AppContext.BaseDirectory, "Plugins");

    public IReadOnlyList<string> GetConfiguredRoots() =>
        PluginRootResolver.SplitConfiguredRoots(options.GetOrCreateAppOptions().PluginPath);

    public string GetStagingRoot(string installRoot, NuGetVersion hostVersion) =>
        Path.Combine(installRoot + ".skycd-staging", hostVersion.Version.ToString(3));
}
