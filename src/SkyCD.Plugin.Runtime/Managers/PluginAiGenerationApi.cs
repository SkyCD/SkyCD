using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.SDK.Capabilities.Ai;

namespace SkyCD.Plugin.Runtime.Managers;

internal sealed class PluginAiGenerationApi(Func<IReadOnlyCollection<DiscoveredPlugin>> getPlugins, ILogger logger)
    : IAiGenerationApi
{
    public IReadOnlyList<AiGenerationTarget> GetTargets() => GetRoutes().Select(route => route.Target).ToArray();

    public Task<IReadOnlyList<AiContent>> GenerateAsync(AiGenerationRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var route in GetRoutes())
        {
            if (route.Target.Id == request.TargetId)
            {
                return route.Provider.GenerateAsync(request with { TargetId = route.LocalId }, cancellationToken);
            }
        }

        throw new AiTargetUnavailableException(request.TargetId);
    }

    private IEnumerable<(AiGenerationTarget Target, string LocalId, IAiGenerationCapability Provider)> GetRoutes()
    {
        foreach (var plugin in getPlugins())
        {
            foreach (var provider in plugin.Capabilities.OfType<IAiGenerationCapability>())
            {
                IReadOnlyList<AiGenerationTarget> targets;
                try
                {
                    targets = provider.GetTargets();
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception, "Could not enumerate AI generation targets for {PluginId}", plugin.Id);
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
