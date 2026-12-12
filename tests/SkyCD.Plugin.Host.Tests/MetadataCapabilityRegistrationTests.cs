using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.Core.DependencyInjection.Registrators;
using SkyCD.Plugin.Host.Indexing;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Plugins;
using Xunit;

namespace SkyCD.Plugin.Host.Tests;

public sealed class MetadataCapabilityRegistrationTests
{
    [Theory]
    [InlineData(nameof(IMetadataGatherer.SourceId))]
    [InlineData(nameof(IMetadataGatherer.GatheringPriority))]
    [InlineData(nameof(IMetadataGatherer.KnownHosts))]
    public void RegistrationSkipsBrokenGathererAndReportsFailingMember(string member)
    {
        using var container = new Container();
        container.RegisterInstance(new PluginConfigurationStore(null!));
        var reports = new List<PluginFailure>();
        void Capture(PluginFailure failure)
        {
            if (failure.PluginId == "fixture.broken-metadata")
                reports.Add(failure);
        }

        PluginFailure.Reported += Capture;
        try
        {
            PluginServiceRegistrator.RegisterServices(container,
                [Plugin("fixture.broken-metadata", new Gatherer(member)), Plugin("fixture.healthy-metadata", new Gatherer())],
                oauthService: null!);

            Assert.Equal(["healthy"], container.Resolve<OnlineMetadataExtensionManager>().SourceIds);
            Assert.True(container.Resolve<MediaExtensionManager>().HasMetadataProviders);
            Assert.True(container.Resolve<IndexWorkItemSequence>().HasWorkItemProviders);
            Assert.True(container.Resolve<MediaTargetExtensionManager>().HasProviders);
            var report = Assert.Single(reports);
            Assert.Contains(member, report.Reason, StringComparison.Ordinal);
            Assert.Contains(nameof(TypeLoadException), report.ExceptionType, StringComparison.Ordinal);
        }
        finally
        {
            PluginFailure.Reported -= Capture;
        }
    }

    private static DiscoveredPlugin Plugin(string id, IMetadataGatherer gatherer) => new()
    {
        Id = id,
        Name = id,
        Version = new Version(1, 0, 0),
        MinHostVersion = new Version(3, 0, 0),
        FileName = id + ".dll",
        Capabilities = [gatherer]
    };

    private sealed class Gatherer(string? failingMember = null) : IMetadataGatherer
    {
        public string SourceId => Read(nameof(SourceId), "healthy");
        public string DisplayName => "Fixture metadata";
        public int GatheringPriority => Read(nameof(GatheringPriority), 0);
        public IReadOnlyList<string> KnownHosts => Read<string[]>(nameof(KnownHosts), []);

        public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
            CancellationToken cancellationToken) => Task.FromResult(MetadataGatheringResult.Skip(SourceId));

        private T Read<T>(string member, T value) => failingMember == member
            ? throw new TypeLoadException("A legacy SDK type is missing.")
            : value;
    }
}
