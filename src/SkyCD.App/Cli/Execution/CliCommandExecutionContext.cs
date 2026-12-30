using System;
using CommandDotNet;
using System.Collections.Generic;
using SkyCD.Core.Plugins.Runtime.FileFormats;
using SkyCD.Cli.Console.Plugins;
using System.Threading;
using SkyCD.Plugin.Runtime.Managers;

namespace SkyCD.Cli.Execution;

internal sealed record CliCommandExecutionContext(
    CliHost Host,
    bool JsonOutput,
    FileFormatManager FileFormatManager,
    CliContributionRegistry Registry,
    IReadOnlyList<CliPluginInventoryEntry> PluginInventory,
    string? PluginDirectory,
    CancellationToken CancellationToken,
    Func<CliCommandExecutionContext, IConsole, CliPluginManagement> CreatePluginManagement);
