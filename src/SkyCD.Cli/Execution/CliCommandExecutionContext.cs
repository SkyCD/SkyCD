using System;
using System.Collections.Generic;
using SkyCD.Cli.Console.Plugins;
using System.Threading;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.Catalog;

namespace SkyCD.Cli.Execution;

internal sealed record CliCommandExecutionContext(
    CliHost Host,
    bool JsonOutput,
    FileFormatManager FileFormatManager,
    CliContributionRegistry Registry,
    IReadOnlyList<CliPluginInventoryEntry> PluginInventory,
    string? PluginDirectory,
    CancellationToken CancellationToken,
    Func<CliPluginManagement>? CreatePluginManagement = null,
    IReadOnlyList<ICatalogImportPluginCapability>? ImportCapabilities = null,
    IReadOnlyList<ICatalogMetadataProvider>? MetadataProviders = null);
