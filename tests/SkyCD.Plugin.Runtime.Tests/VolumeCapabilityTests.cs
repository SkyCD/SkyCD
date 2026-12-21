using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections.Concurrent;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.Runtime.Collections;
using SkyCD.Plugin.Runtime.Factories;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class VolumeCapabilityTests
{
    private static readonly MetadataGatheringInput Volume = new() { Path = "E:\\" };

    private static IReadOnlyList<MediaRootProviderCapture> Capture(MediaRootMetadataProvider manager) =>
        manager.CaptureAsync(Volume, new Dictionary<string, object?>(), default).GetAwaiter().GetResult();

    [Fact]
    public void AssemblyDiscoveryHonorsEnabledStateAndExposesMediaTargetCapability()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(Assembly.GetExecutingAssembly());
        Assert.Contains(plugin.Capabilities, capability => capability is FakeVolumeCapability);
        var descriptor = plugin.ToDocument();

        var enabled = new DiscoveredPluginCollection();
        descriptor.IsEnabled = false;
        enabled.Import([plugin], [descriptor]);
        Assert.Empty(enabled);

        descriptor.IsEnabled = true;
        enabled.Import([plugin], [descriptor]);
        var manager = new MediaRootMetadataProvider(enabled.SelectMany(p => p.Capabilities
            .OfType<IMetadataGathererCapability>()
            .Select(capability => new MediaProvider(p.Id, p.Version.ToString(), capability))));
        var capture = Assert.Single(Capture(manager));
        Assert.Equal("fake-serial", capture.Properties["fakeSerial"]);
    }

    [Fact]
    public void FailingProvider_IsIsolatedAndDoesNotBreakCapture()
    {
        var manager = new MediaRootMetadataProvider([
            new MediaProvider("a", "1", new FakeVolumeCapability { Fail = true }),
            new MediaProvider("b", "1", new FakeVolumeCapability())]);

        var capture = Assert.Single(Capture(manager));

        Assert.Equal("fake-serial", capture.Properties["fakeSerial"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailingDescriptor_IsReportedAndSkippedWithoutLosingHealthyValues(bool throwsCancellation)
    {
        var broken = new FakeVolumeCapability
        {
            DescriptorException = throwsCancellation
                ? new OperationCanceledException()
                : new InvalidOperationException("Private descriptor failure")
        };
        var manager = new MediaRootMetadataProvider([
            new MediaProvider("broken", "1", broken),
            new MediaProvider("a", "1", new FakeVolumeCapability { Text = "low" }),
            new MediaProvider("z", "1", new FakeVolumeCapability { Text = "high", Priority = 100 })]);
        var failures = new ConcurrentBag<PluginFailure>();
        void CaptureFailure(PluginFailure failure) => failures.Add(failure);
        PluginFailure.Reported += CaptureFailure;
        try
        {
            var captures = Capture(manager);
            Assert.Equal(["z", "a"], captures.Select(capture => capture.PluginId));
            Assert.Equal("high", captures[0].Properties["fakeSerial"]);
            Assert.Equal("low", captures[1].Properties["fakeSerial"]);
            Assert.False(broken.WasCaptured);
            Assert.Contains(failures, failure => failure.Operation == "media");
        }
        finally
        {
            PluginFailure.Reported -= CaptureFailure;
        }
    }

    [Fact]
    public void DescriptorCancellation_WithoutCallerCancellation_IsIsolated()
    {
        var manager = new MediaRootMetadataProvider([
            new MediaProvider("a", "1", new FakeVolumeCapability
            {
                DescriptorException = new OperationCanceledException()
            })]);

        Assert.Empty(Capture(manager));
    }

    [Fact]
    public void ProvidersKeepDeterministicPrecedence()
    {
        var manager = new MediaRootMetadataProvider([
            new MediaProvider("z", "2", new FakeVolumeCapability { Text = "z-value" }),
            new MediaProvider("a", "1", new FakeVolumeCapability { Text = "a-value" })]);

        var captures = Capture(manager);

        Assert.Equal(["a", "z"], captures.Select(capture => capture.PluginId));
    }

    [Fact]
    public void HigherPriorityProviderIsOrderedFirst()
    {
        var manager = new MediaRootMetadataProvider([
            new MediaProvider("a", "1", new FakeVolumeCapability { Text = "low" }),
            new MediaProvider("z", "1", new FakeVolumeCapability { Priority = 100, Text = "high" })]);

        var captures = Capture(manager);

        Assert.Equal(["z", "a"], captures.Select(capture => capture.PluginId));
        Assert.Equal("high", captures[0].Properties["fakeSerial"]);
    }

    [Fact]
    public void PluginPriorityOverridesTheTargetDescriptor()
    {
        var manager = new MediaRootMetadataProvider([
            new MediaProvider("a", "1", new FakeVolumeCapability { Priority = 10 }),
            new MediaProvider("z", "1", new FakeVolumeCapability { Priority = -10 })
            {
                PriorityOverride = 20
            }]);

        Assert.Equal(["z", "a"], Capture(manager).Select(capture => capture.PluginId));
    }

    [Fact]
    public async Task CallerCancellation_IsObserved()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var manager = new MediaRootMetadataProvider([new MediaProvider("a", "1", new FakeVolumeCapability
            { DescriptorException = new InvalidOperationException("Must not read after cancellation") })]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            manager.CaptureAsync(Volume, new Dictionary<string, object?>(), cancellation.Token));
    }

    [Fact]
    public async Task NullTarget_Throws()
    {
        var manager = new MediaRootMetadataProvider([new MediaProvider("a", "1", new FakeVolumeCapability())]);

        await Assert.ThrowsAsync<ArgumentNullException>(() => manager.CaptureAsync(null!, new Dictionary<string, object?>(), default));
    }

    [Fact]
    public void EmptyProviderList_CapturesNothing()
    {
        var manager = new MediaRootMetadataProvider([]);

        Assert.False(manager.HasProviders);
        Assert.Empty(Capture(manager));
    }
}

public sealed class FakeVolumeCapability : IMetadataGathererCapability
{

    public bool Fail { get; init; }
    public int Priority { get; init; }
    public string Text { get; init; } = "fake-serial";

    public Exception? DescriptorException { get; init; }
    public Action? OnDescriptorRead { get; init; }
    public bool WasCaptured { get; private set; }

    public int GatheringPriority
    {
        get
        {
            OnDescriptorRead?.Invoke();
            if (DescriptorException is not null)
            {
                throw DescriptorException;
            }

            return Priority;
        }
    }

    public string SourceId => "test-volume";
    public string DisplayName => "Test volume";

    public bool IsSupported(MetadataGatheringInput input) =>
        input.FileName is null && input.Path is not null;

    public Task<MetadataGatheringResult> GatherAsync(MetadataGatheringInput input, IDictionary<string, object> properties,
            CancellationToken cancellationToken)
    {
        WasCaptured = true;
        if (Fail)
        {
            throw new InvalidOperationException("Private plugin failure");
        }

        properties["fakeSerial"] = Text;
        return Task.FromResult(MetadataGatheringResult.Success(SourceId));
    }
}
