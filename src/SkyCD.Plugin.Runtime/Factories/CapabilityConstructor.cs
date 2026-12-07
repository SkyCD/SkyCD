using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.OAuth;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.Factories;

internal static class CapabilityConstructor
{
    // Keep the existing precedence for equal-length constructors.
    internal enum Service
    {
        Unsupported = 0,
        OAuth = 1,
        Network = 2,
        Http = 4,
        Icon = 8,
        Dialog = 16
    }

    private static readonly IReadOnlyDictionary<Type, Service> Services = new Dictionary<Type, Service>
    {
        [typeof(IHostDialogService)] = Service.Dialog,
        [typeof(IPluginIconResolver)] = Service.Icon,
        [typeof(IHttpClient)] = Service.Http,
        [typeof(INetworkAvailability)] = Service.Network,
        [typeof(IOAuthService)] = Service.OAuth
    };

    // MetadataLoadContext types cannot be compared directly to runtime types.
    private static readonly IReadOnlyDictionary<string, Service> MetadataServices = Services
        .ToDictionary(entry => entry.Key.FullName!, entry => entry.Value, StringComparer.Ordinal);

    internal static bool HasSupportedConstructor(Type metadataType) =>
        Match(metadataType, type => MetadataServices.GetValueOrDefault(type.FullName ?? string.Empty)).Any();

    internal static Candidate? FindBest(Type runtimeType, bool hasOAuth) =>
        Match(runtimeType, type => Services.GetValueOrDefault(type))
            .Where(candidate => hasOAuth || !candidate.Services.Contains(Service.OAuth))
            .OrderByDescending(candidate => candidate.Services.Length)
            .ThenByDescending(candidate => candidate.Services.Sum(service => (int)service))
            .FirstOrDefault();

    private static IEnumerable<Candidate> Match(Type type, Func<Type, Service> identifyService) =>
        type.GetConstructors()
            .Select(constructor => new Candidate(constructor,
                constructor.GetParameters().Select(parameter => identifyService(parameter.ParameterType)).ToArray()))
            .Where(candidate => !candidate.Services.Contains(Service.Unsupported));

    internal sealed record Candidate(ConstructorInfo Constructor, Service[] Services);
}
