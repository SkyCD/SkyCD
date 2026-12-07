using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.OnlineMetadata.Sources;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Loading;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Networking;
using Xunit;

namespace SkyCD.TestSupport;

/// <summary>
/// Reads the recorded HTML bodies the online metadata plugin tests run against. The file is source-linked
/// into every online metadata test project because <see cref="StubFetcher"/> implements a plugin-internal
/// seam, so neither type can live in the shared <c>SkyCD.TestSupport</c> assembly.
/// </summary>
internal static class OnlineMetadataFixtures
{
    /// <summary>Reads a recorded body copied to <c>Fixtures/OnlineMetadata</c> in the test output.</summary>
    public static string Read(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "OnlineMetadata", name));
}

/// <summary>A canned web fetcher: it records requested URLs and returns fixed bodies or raises failures.</summary>
internal sealed class StubFetcher : IWebFetcher
{
    private readonly Func<string, string?> handler;

    public StubFetcher(Func<string, string?> handler) => this.handler = handler;

    public StubFetcher(string body) : this(_ => body)
    {
    }

    public List<string> Requested { get; } = [];

    public Task<string> GetStringAsync(string url, CancellationToken cancellationToken)
    {
        Requested.Add(url);
        cancellationToken.ThrowIfCancellationRequested();
        var body = handler(url);
        if (body is null) throw new HttpRequestException($"stub returned no content for {url}");
        return Task.FromResult(body);
    }
}

internal sealed class StubMetadataHttpClient(string body) : IHttpClient
{
    public List<(Uri? Uri, HttpMethod Method, string UserAgent, CancellationToken Token)> Requests { get; } = [];

    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken,
        TimeSpan minimumRequestInterval = default)
    {
        Requests.Add((request.RequestUri, request.Method, request.Headers.UserAgent.ToString(), cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(body)
        });
    }
}

internal static class OnlineMetadataDiscovery
{
    public static IOnlineMetadataSourceCapability Discover<TPlugin>(IHttpClient http)
        where TPlugin : IOnlineMetadataSourceCapability
    {
        var assembly = typeof(TPlugin).Assembly;
        var platformAssemblies = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var resolver = new PathAssemblyResolver(platformAssemblies.Append(assembly.Location));
        var entries = PluginEntryScanner.FindEntryAssemblyPaths(AppContext.BaseDirectory, resolver);
        Assert.Contains(assembly.Location, entries);

        var plugin = new DiscoveredPluginFactory(resolveHttpClient: () => http).BuildFromAssembly(assembly);
        return Assert.IsType<TPlugin>(Assert.Single(plugin.Capabilities.OfType<IOnlineMetadataSourceCapability>()));
    }
}
