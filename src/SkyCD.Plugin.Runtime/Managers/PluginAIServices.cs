using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.SDK.ArtificialIntelligence;
using SkyCD.SDK.ArtificialIntelligence.Models;
using SkyCD.SDK.ArtificialIntelligence.Exceptions;

namespace SkyCD.Plugin.Runtime.Managers;

internal sealed class PluginAIServices(Func<IReadOnlyCollection<DiscoveredPlugin>> getPlugins, ILogger logger)
    : IArtifactIntelligentService
{
    public IReadOnlyDictionary<string, IArtificialIntelligenceService> AvailableServices
    {
        get
        {
            var services = new Dictionary<string, IArtificialIntelligenceService>(StringComparer.Ordinal);
            foreach (var route in GetServices())
            {
                services.TryAdd(route.Id, new QualifiedService(route.Id, route.Service, AskAsync));
            }

            return new ReadOnlyDictionary<string, IArtificialIntelligenceService>(services);
        }
    }

    public Task<AIResponse> AskAsync(string aiServiceId, string text, string? instructions = null,
        AttachedFile[]? files = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var route in GetServices())
        {
            if (route.Id == aiServiceId)
                return route.Service.AskAsync(text, instructions, files, cancellationToken);
        }

        throw new AiTargetUnavailableException();
    }

    private IEnumerable<(string Id, IArtificialIntelligenceService Service)> GetServices()
    {
        foreach (var plugin in getPlugins())
        {
            foreach (var provider in plugin.Capabilities.OfType<IArtifactIntelligentServicesProviderCapability>())
            {
                IReadOnlyList<IArtificialIntelligenceService> services;
                try
                {
                    services = provider.AvailableAIServiceProviders;
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception, "Could not enumerate AI services for {PluginId}", plugin.Id);
                    continue;
                }

                foreach (var service in services)
                {
                    yield return ($"{Uri.EscapeDataString(plugin.Id)}/{Uri.EscapeDataString(service.Id)}", service);
                }
            }
        }
    }

    private sealed class QualifiedService(string id, IArtificialIntelligenceService service,
        Func<string, string, string?, AttachedFile[]?, CancellationToken, Task<AIResponse>> ask) : IArtificialIntelligenceService
    {
        public string Id => id;
        public string Name => service.Name;
        public string Model => service.Model;
        public AIReasoningLevel Reasoning => service.Reasoning;
        public bool? IsThinking => service.IsThinking;
        public long ContextWindow => service.ContextWindow;
        public byte[] Icon => service.Icon;
        public string ProcessingLocation => service.ProcessingLocation;
        public IReadOnlyList<string> AttachmentMediaTypes => service.AttachmentMediaTypes;

        public Task<AIResponse> AskAsync(string text, string? instructions = null, AttachedFile[]? files = null,
            CancellationToken cancellationToken = default) =>
            ask(Id, text, instructions, files, cancellationToken);
    }
}
