using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.SDK.Capabilities.AiText;

namespace SkyCD.Plugin.Runtime.Managers;

internal sealed class PluginAiTextGenerationApi(Func<IReadOnlyCollection<DiscoveredPlugin>> getPlugins, ILogger logger)
    : IAiTextGenerationApi
{
    public IReadOnlyList<AiTextTarget> GetTargets() => GetRoutes().Select(route => route.Target).ToArray();

    public Task<string> GenerateTextAsync(AiTextRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var route in GetRoutes())
        {
            if (route.Target.Id == request.TargetId)
            {
                return route.Provider.GenerateTextAsync(request with { TargetId = route.LocalId }, cancellationToken);
            }
        }

        throw new AiTargetUnavailableException(request.TargetId);
    }

    private IEnumerable<(AiTextTarget Target, string LocalId, IAiTextGenerationCapability Provider)> GetRoutes()
    {
        foreach (var plugin in getPlugins())
        {
            foreach (var provider in plugin.Capabilities.OfType<IAiTextGenerationCapability>())
            {
                IReadOnlyList<AiTextTarget> targets;
                try
                {
                    targets = provider.GetTargets();
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception, "Could not enumerate AI text targets for {PluginId}", plugin.Id);
                    continue;
                }

                foreach (var target in targets)
                {
                    var id = $"{Uri.EscapeDataString(plugin.Id)}/{Uri.EscapeDataString(target.Id)}";
                    yield return (target with { Id = id }, target.Id, provider);
                }
            }
        }
    }
}
