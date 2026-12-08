using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Loading;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Networking;
using Xunit;

namespace SkyCD.TestSupport;

/// <summary>Reads the recorded bodies used by the online metadata plugin tests.</summary>
internal static class OnlineMetadataFixtures
{
    /// <summary>Reads a recorded body copied to <c>Fixtures/OnlineMetadata</c> in the test output.</summary>
    public static string Read(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "OnlineMetadata", name));
}

internal static class OnlineMetadataTestRequest
{
    internal static OnlineMetadataRequest ForVideo(string? query, string? url, string language) =>
        new(query, url, language) { File = FileWithType("Video/mp4") };

    internal static OnlineMetadataFile FileWithType(string? contentType) => new(contentType, new StubMediaSource());

    private sealed class StubMediaSource : IMediaSource
    {
        public long Length => 1;

        public ValueTask<ReadOnlyMemory<byte>> ReadAsync(long offset, int count, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The online lookup must not read file bytes.");
    }
}

internal sealed class StubMetadataHttpClient(Func<string, string?> handler) : IHttpClient
{
    public StubMetadataHttpClient(string body) : this(_ => body)
    {
    }

    public List<(Uri? Uri, HttpMethod Method, CancellationToken Token, TimeSpan Interval)> Requests { get; } = [];

    public IEnumerable<string> Requested => Requests.Select(request => request.Uri!.OriginalString);

    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken,
        TimeSpan minimumRequestInterval = default)
    {
        Requests.Add((request.RequestUri, request.Method, cancellationToken, minimumRequestInterval));
        cancellationToken.ThrowIfCancellationRequested();
        var body = handler(request.RequestUri!.OriginalString);
        return Task.FromResult(body is null
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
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
