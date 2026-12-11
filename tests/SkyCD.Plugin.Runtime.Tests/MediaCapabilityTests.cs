using KnownPropertyKeys = SkyCD.SDK.Capabilities.Properties.KnownPropertyKeys;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.Runtime.Collections;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class MediaCapabilityTests
{
    [Fact]
    public async Task AssemblyDiscoveryHonorsEnabledStateAndPreservesExistingCapabilities()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(Assembly.GetExecutingAssembly());
        Assert.Contains(plugin.Capabilities, c => c is FakeMediaCapability);
        Assert.Contains(plugin.Capabilities, c => c is not IMetadataGatherer);
        var descriptor = plugin.ToDocument();
        var enabled = new DiscoveredPluginCollection();
        descriptor.IsEnabled = false;
        enabled.Import([plugin], [descriptor]);
        Assert.Empty(enabled);
        descriptor.IsEnabled = true;
        enabled.Import([plugin], [descriptor]);
        var manager = new MediaExtensionManager(enabled.SelectMany(p => p.Capabilities.Select(c =>
            new MediaProvider(p.Id, p.Version.ToString(), c))));
        var results = await manager.ProcessAsync(new MediaScanItem(".fake", null, 3), Open);
        var result = Assert.Single(results, r => r.Descriptor?.SchemaId == "test");
        Assert.Equal(plugin.Id, result.PluginId);
        Assert.Equal(plugin.Version.ToString(), result.PluginVersion);
        Assert.Equal(3L, result.Properties!["length"]);
    }

    [Fact]
    public async Task SourceBudgetFailureIsIsolatedAndStreamDisposed()
    {
        var stream = new MemoryStream([1, 2, 3]);
        var manager = Create(new FakeMediaCapability(), new MediaExecutionLimits(SourceBytes: 2));
        var result = Assert.Single(await manager.ProcessAsync(new MediaScanItem(".fake", null, 3), _ => Task.FromResult<Stream>(stream)));
        Assert.True(result.Failed);
        Assert.False(stream.CanRead);
    }

    [Fact]
    public async Task WholeFileReadBudgetAllowsExtractionBeyondDefaultSourceLimit()
    {
        var defaults = new MediaExecutionLimits(SourceBytes: 2, ArtifactBytes: 128);
        var manager = Create(new FakeMediaCapability(), defaults);
        var item = new MediaScanItem(".fake", null, 3);

        var limits = manager.GetWholeFileReadLimits(item.Length);
        Assert.Equal(defaults with { SourceBytes = 3 }, limits);
        var result = Assert.Single(await manager.ProcessAsync(item, Open, limits: limits));
        Assert.False(result.Failed);
        Assert.Equal(3L, result.Properties!["length"]);
        Assert.True(Assert.Single(await manager.ProcessAsync(item, Open)).Failed);
    }

    [Fact]
    public async Task PreviewArtifactsAreBoundedAndCopied()
    {
        var plugin = new FakePreviewCapability();
        var manager = Create(plugin);
        var result = Assert.Single(await manager.ProcessAsync(new MediaScanItem(".fake", null, 3), Open));
        plugin.Bytes[0] = 99;
        Assert.Equal(1, Assert.IsType<MediaPreviewArtifact>(result.Properties![KnownPropertyKeys.Thumbnail]).Data.Span[0]);
        Assert.Equal(4, Assert.IsType<MediaPreviewArtifact>(result.Properties![KnownPropertyKeys.CoverImage]).Data.Span[0]);
        manager = Create(plugin, new MediaExecutionLimits(ArtifactBytes: 3));
        Assert.True(Assert.Single(await manager.ProcessAsync(new MediaScanItem(".fake", null, 3), Open)).Failed);
    }

    [Fact]
    public async Task ProvidersKeepCollidingKeysWithDeterministicPrecedence()
    {
        var manager = new MediaExtensionManager([
            new MediaProvider("z", "2", new FakeMediaCapability()),
            new MediaProvider("a", "1", new FakeMediaCapability())]);
        var results = await manager.ProcessAsync(new MediaScanItem(".fake", null, 3), Open);
        Assert.Equal(new[] { "a", "z" }, results.Select(r => r.PluginId));
        Assert.All(results, r => Assert.Equal("length", Assert.Single(r.Properties!).Key));
    }

    [Fact]
    public async Task ErrorsDoNotPreventOtherProviders()
    {
        var manager = new MediaExtensionManager([
            new MediaProvider("a", "1", new FakeMediaCapability { Fail = true }),
            new MediaProvider("b", "1", new FakeMediaCapability())]);
        var results = await manager.ProcessAsync(new MediaScanItem(".fake", null, 3), Open);
        Assert.Single(results, r => r.Failed);
        Assert.Single(results, r => !r.Failed);
    }

    [Fact]
    public async Task TimeoutAndCallerCancellationAreDistinct()
    {
        var manager = Create(new FakeMediaCapability { Delay = true }, new MediaExecutionLimits(TimeoutMilliseconds: 50));
        Assert.True(Assert.Single(await manager.ProcessAsync(new MediaScanItem(".fake", null, 3), Open)).TimedOut);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => manager.ProcessAsync(
            new MediaScanItem(".fake", null, 3), Open, cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task UncooperativeWorkerRetainsSlotAndDisposesStreamOnExit()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var manager = Create(new BlockedMediaCapability(entered, release),
            new MediaExecutionLimits(Concurrency: 1, TimeoutMilliseconds: 200));
        var opens = 0;
        Task<Stream> OpenTracked(CancellationToken token)
        {
            Interlocked.Increment(ref opens);
            return Task.FromResult<Stream>(new DisposalStream(exited));
        }
        try
        {
            var first = manager.ProcessAsync(new MediaScanItem(".fake", null, 3), OpenTracked);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(Assert.Single(await first).TimedOut);
            Assert.True(Assert.Single(await manager.ProcessAsync(new MediaScanItem(".fake", null, 3), OpenTracked)).TimedOut);
            Assert.Equal(1, opens);
            Assert.False(exited.Task.IsCompleted);
        }
        finally
        {
            release.TrySetResult();
            await exited.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
    }

    [Fact]
    public async Task LocalMetadataProvider_IsSkippedWithoutAPathInsteadOfFailing()
    {
        var provider = new FakeLocalMetadataCapability();
        var manager = new MediaExtensionManager([new MediaProvider("test", "1", provider)]);

        Assert.True(manager.HasMetadataProviders);
        var results = await manager.ProcessAsync(new MediaScanItem(".fake", null, 3), Open,
            selection: MediaProviderSelection.StandardMetadata);

        Assert.Empty(results);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task LocalMetadataProvider_ReceivesTheValidatedContext()
    {
        var provider = new FakeLocalMetadataCapability();
        var manager = new MediaExtensionManager([new MediaProvider("test", "1", provider)]);
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("evidence.bin");

        var results = await manager.ProcessAsync(new MediaScanItem(".fake", "application/fake", 3), Open,
            selection: MediaProviderSelection.StandardMetadata, sourcePath: path);

        var result = Assert.Single(results);
        Assert.False(result.Failed);
        Assert.Equal(path, result.Properties!["evidence"]);
        Assert.Equal(path, provider.Context.Path);
        Assert.Equal(Path.GetExtension(path).TrimStart('.'), provider.Context.Extension);
        Assert.Equal("application/fake", provider.Context.ContentType);
        Assert.Equal(3L, provider.Context.Length);
    }

    [Fact]
    public async Task LocalMetadataProvider_IsIsolatedWhenItBreaksTheSchema()
    {
        var manager = new MediaExtensionManager(
            [new MediaProvider("test", "1", new FakeLocalMetadataCapability { InvalidValue = true })],
            new MediaExecutionLimits());

        var result = Assert.Single(await manager.ProcessAsync(new MediaScanItem(".fake", null, 3), Open,
            selection: MediaProviderSelection.StandardMetadata, sourcePath: Path.GetFullPath("somewhere.bin")));

        Assert.True(result.Failed);
    }

    [Fact]
    public void LocalMetadataProvider_IsResolvedForStandardMetadataOnly()
    {
        var manager = new MediaExtensionManager([new MediaProvider("test", "1", new FakeLocalMetadataCapability())]);
        var item = new MediaScanItem(".fake", null, 3);

        Assert.Single(manager.ResolveProviders(item, MediaProviderSelection.StandardMetadata));
        Assert.Empty(manager.ResolveProviders(item, MediaProviderSelection.OptInMetadata));
    }

    [Fact]
    public async Task LocalPreviewProvider_IsSkippedWithoutAPathInsteadOfFailing()
    {
        var provider = new FakeLocalPreviewCapability();
        var manager = new MediaExtensionManager([new MediaProvider("test", "1", provider)]);

        Assert.True(manager.HasStandardPreviewProviders);
        var results = await manager.ProcessAsync(new MediaScanItem(".fake", null, 3), Open,
            selection: MediaProviderSelection.StandardMetadata);

        Assert.Empty(results);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task LocalPreviewProvider_ReceivesTheValidatedContextAndCopiesArtifacts()
    {
        var provider = new FakeLocalPreviewCapability();
        var manager = new MediaExtensionManager([new MediaProvider("test", "1", provider)]);
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("launcher.desktop");

        var results = await manager.ProcessAsync(new MediaScanItem(".fake", "application/fake", 3), Open,
            selection: MediaProviderSelection.StandardMetadata, sourcePath: path);

        var result = Assert.Single(results);
        Assert.False(result.Failed);
        provider.Bytes[0] = 99;
        Assert.Equal(1, Assert.IsType<MediaPreviewArtifact>(result.Properties![KnownPropertyKeys.Thumbnail]).Data.Span[0]);
        Assert.Equal(path, provider.Context.Path);
        Assert.Equal(Path.GetExtension(path).TrimStart('.'), provider.Context.Extension);
        Assert.Equal("application/fake", provider.Context.ContentType);
        Assert.Equal(3L, provider.Context.Length);
    }

    [Fact]
    public void LocalPreviewProvider_IsResolvedAsAFileGatherer()
    {
        var manager = new MediaExtensionManager([new MediaProvider("test", "1", new FakeLocalPreviewCapability())]);
        var item = new MediaScanItem(".fake", null, 3);

        Assert.Single(manager.ResolveProviders(item, MediaProviderSelection.Standard));
        Assert.Single(manager.ResolveProviders(item, MediaProviderSelection.StandardMetadata));
        Assert.Empty(manager.ResolveProviders(item, MediaProviderSelection.OptInMetadata));
        Assert.True(manager.HasMetadataProviders);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GathererReadsHeaderAndTailWithinOneBudget(bool forwardOnly)
    {
        byte[] bytes = [1, 2, 3, 4, 5, 6, 7, 8];
        using Stream source = forwardOnly ? new NonSeekableStream(bytes) : new MemoryStream(bytes);
        var manager = Create(new HeaderAndTailGatherer(), new MediaExecutionLimits(SourceBytes: bytes.Length));
        var result = Assert.Single(await manager.ProcessAsync(new MediaScanItem(".script", null, bytes.Length),
            _ => Task.FromResult(source)));
        Assert.False(result.Failed);
        Assert.Equal(108L, result.Properties!["value"]);
    }

    [Fact]
    public async Task DiscoveredGatherersRouteByHeaderOnASharedExtension()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(Assembly.GetExecutingAssembly());
        var manager = new MediaExtensionManager(plugin.Capabilities
            .Where(capability => capability is ProbeAcceptingMetadataCapability or ProbeRejectingMetadataCapability)
            .Select(capability => new MediaProvider(plugin.Id, plugin.Version.ToString(), capability)));

        var result = Assert.Single(await manager.ProcessAsync(new MediaScanItem(".probe", null, 8),
            _ => Task.FromResult<Stream>(new MemoryStream([1, 2, 3, 4, 5, 6, 7, 8]))));
        Assert.Equal(typeof(ProbeAcceptingMetadataCapability).FullName, result.Capability);
        Assert.Equal("accept", result.Properties!["format"]);
    }

    private sealed class HeaderAndTailGatherer() : TestFileGatherer("script", new FileMetadataOutput("script", 1, ["value"]) { Extensions = [".script"] })
    {
        public override async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken token)
        {
            var bytes = new byte[8];
            await input.Stream.ReadExactlyAsync(bytes.AsMemory(0, 4), token);
            await input.Stream.ReadExactlyAsync(bytes.AsMemory(4, 4), token);
            properties["value"] = bytes[0] * 100L + bytes[7];
            return MetadataGatheringResult.Success(SourceId);
        }
    }

    private sealed class NonSeekableStream(byte[] data) : Stream
    {
        private readonly MemoryStream inner = new(data);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position
        {
            get => inner.Position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class BlockedMediaCapability(TaskCompletionSource entered, TaskCompletionSource release)
        : TestFileGatherer("blocked", new FileMetadataOutput("blocked", 1, []) { Extensions = [".fake"] })
    {
        public override async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
            IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken token)
        {
            _ = input.Stream;
            entered.TrySetResult();
            await release.Task;
            return MetadataGatheringResult.Success(SourceId);
        }
    }

    private sealed class DisposalStream(TaskCompletionSource disposed) : MemoryStream
    {
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            disposed.TrySetResult();
        }
    }

    private static MediaExtensionManager Create(SkyCD.SDK.Capabilities.IPluginCapability capability,
        MediaExecutionLimits? limits = null) => new([new MediaProvider("test", "1", capability)], limits);

    private static Task<Stream> Open(CancellationToken token) => Task.FromResult<Stream>(new MemoryStream([1, 2, 3]));
}

public abstract class TestFileGatherer(string id, FileMetadataOutput descriptor) : IMetadataGatherer
{
    public string SourceId => id;
    public string DisplayName => id;
    public MetadataGatheringScope Scopes => MetadataGatheringScope.File;
    public IReadOnlyList<string> SupportedExtensions => descriptor.Extensions;
    public IReadOnlyList<string> SupportedContentTypes => descriptor.ContentTypes;
    public int GatheringPriority => descriptor.Priority;
    public bool IsOptIn => descriptor.IsOptIn;
    public string OutputSchemaId => descriptor.SchemaId;
    public int OutputSchemaVersion => descriptor.SchemaVersion;
    public IReadOnlyList<string> OutputPropertyKeys => descriptor.PropertyKeys;
    public IReadOnlyDictionary<string, string>? OutputUnits => descriptor.Units;
    public virtual bool IsSupported(MetadataTarget target, MetadataGatheringInput input, IDictionary<string, object> properties) =>
        input.FileName is not null;
    public Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
        CancellationToken token) => Task.FromResult(MetadataGatheringResult.Skip(SourceId));
    public abstract Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
        MetadataGatheringInput input, CancellationToken token);
}

public sealed class FakeMediaCapability()
    : TestFileGatherer("test", new FileMetadataOutput("test", 1, ["length"], new Dictionary<string, string> { ["length"] = "byte" }) { Extensions = [".fake"], ContentTypes = ["application/fake"] })
{
    public bool Delay { get; init; }
    public bool Fail { get; init; }

    public override async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
        MetadataGatheringInput input, CancellationToken token)
    {
        if (Fail) throw new IOException("Private plugin failure");
        if (Delay) await Task.Delay(Timeout.Infinite, token);
        var bytes = new byte[3];
        await input.Stream.ReadExactlyAsync(bytes, token);
        input.Progress?.Report(new MediaProgress(1));
        properties["length"] = (long)bytes.Length;
        return MetadataGatheringResult.Success(SourceId);
    }
}

public sealed class FakeLocalMetadataCapability()
    : TestFileGatherer("local-test", new FileMetadataOutput("local-test", 1, ["evidence"]) { Extensions = ["*"] })
{
    public bool InvalidValue { get; init; }
    public int Calls { get; private set; }
    public (string Path, string? Extension, object? ContentType, object? Length) Context { get; private set; }

    public override bool IsSupported(MetadataTarget target, MetadataGatheringInput input, IDictionary<string, object> properties) =>
        target.Kind == MetadataTargetKind.FilePath;

    public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
        MetadataGatheringInput input, CancellationToken token)
    {
        Calls++;
        properties.TryGetValue(KnownPropertyKeys.MimeType, out var contentType);
        properties.TryGetValue("Length", out var length);
        Context = (target.Value, input.FileExtension, contentType, length);
        properties["evidence"] = InvalidValue ? new object() : target.Value;
        return Task.FromResult(MetadataGatheringResult.Success(SourceId));
    }
}

public sealed class FakePreviewCapability()
    : TestFileGatherer("preview", new FileMetadataOutput("preview", 1, [KnownPropertyKeys.CoverImage, KnownPropertyKeys.Thumbnail]) { Extensions = [".fake"] })
{
    public byte[] Bytes { get; } = [1, 2, 3];

    public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
        MetadataGatheringInput input, CancellationToken token)
    {
        properties[KnownPropertyKeys.CoverImage] = new MediaPreviewArtifact("image/jpeg", new byte[] { 4, 5, 6 });
        properties[KnownPropertyKeys.Thumbnail] = new MediaPreviewArtifact("image/png", Bytes);
        return Task.FromResult(MetadataGatheringResult.Success(SourceId));
    }
}

public sealed class FakeLocalPreviewCapability()
    : TestFileGatherer("local-preview", new FileMetadataOutput("local-preview", 1, [KnownPropertyKeys.Thumbnail]) { Extensions = [".fake"] })
{
    public int Calls { get; private set; }
    public (string Path, string? Extension, object? ContentType, object? Length) Context { get; private set; }
    public byte[] Bytes { get; } = [1, 2, 3];

    public override bool IsSupported(MetadataTarget target, MetadataGatheringInput input, IDictionary<string, object> properties) =>
        target.Kind == MetadataTargetKind.FilePath;

    public override Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
        MetadataGatheringInput input, CancellationToken token)
    {
        Calls++;
        properties.TryGetValue(KnownPropertyKeys.MimeType, out var contentType);
        properties.TryGetValue("Length", out var length);
        Context = (target.Value, input.FileExtension, contentType, length);
        properties[KnownPropertyKeys.Thumbnail] = new MediaPreviewArtifact("image/png", Bytes);
        return Task.FromResult(MetadataGatheringResult.Success(SourceId));
    }
}

public sealed class ProbeAcceptingMetadataCapability()
    : TestFileGatherer("probe-accept", new FileMetadataOutput("probe-accept", 1, ["format"]) { Extensions = [".probe"] })
{
    public override async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
        MetadataGatheringInput input, CancellationToken token)
    {
        var bytes = new byte[4];
        await input.Stream.ReadExactlyAsync(bytes, token);
        if (bytes[0] != 1) return MetadataGatheringResult.Skip(SourceId);
        properties["format"] = "accept";
        return MetadataGatheringResult.Success(SourceId);
    }
}

public sealed class ProbeRejectingMetadataCapability()
    : TestFileGatherer("probe-reject", new FileMetadataOutput("probe-reject", 1, ["format"]) { Extensions = [".probe"] })
{
    public override async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target, IDictionary<string, object> properties,
        MetadataGatheringInput input, CancellationToken token)
    {
        var bytes = new byte[4];
        await input.Stream.ReadExactlyAsync(bytes, token);
        if (bytes[0] != 2) return MetadataGatheringResult.Skip(SourceId);
        properties["format"] = "reject";
        return MetadataGatheringResult.Success(SourceId);
    }
}
