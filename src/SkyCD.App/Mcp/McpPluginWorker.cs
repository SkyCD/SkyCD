using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Cli.Mcp;
using SkyCD.Core.BackgroundServices;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.Mcp;

namespace SkyCD.App.Mcp;

internal sealed class McpPluginWorker(PluginManager plugins, AppOptionsDocumentRepository optionsRepository)
    : IAppBackgroundService
{
    private IMcpServerCapability? active;

    public string? BaseUrl => Volatile.Read(ref active)?.BaseUrl;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var options = optionsRepository.GetOrCreateAppOptions();
        var server = options.IsMcpServerEnabled ? GetServer() : null;
        if (!ReferenceEquals(active, server))
        {
            await StopAsync(cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref active, server);
        }

        if (server is not null)
        {
            var port = Math.Clamp(options.McpPort, 1, 65535);
            await server.ApplyConfigurationAsync(port, options.ExposedMcpTools, CreateToolProvider(port),
                cancellationToken);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref active) is { } server)
        {
            await server.StopAsync(cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref active, null);
        }
    }

    public Task<IReadOnlyList<CliMcpToolDescriptor>> ListToolsAsync(CancellationToken cancellationToken)
        => GetServer() is null
            ? Task.FromResult<IReadOnlyList<CliMcpToolDescriptor>>([])
            : CreateToolProvider(optionsRepository.GetOrCreateAppOptions().McpPort).ListToolsAsync(cancellationToken);

    private IMcpServerCapability? GetServer() => plugins.GetCapabilities<IMcpServerCapability>().FirstOrDefault();

    private static CliMcpBridge CreateToolProvider(int port) => new($"http://127.0.0.1:{port}/mcp");
}
