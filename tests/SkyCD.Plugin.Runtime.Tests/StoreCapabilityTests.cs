using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Plugin.Runtime.Factories;
using Xunit;
using SkyCD.SDK.Models;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class StoreCapabilityTests
{
    [Fact]
    public async Task DiscoveredCapabilities_RegisterSameInstanceAndExecuteThroughContracts()
    {
        // The implementation lives in a different assembly from the SDK contracts.
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(Assembly.GetExecutingAssembly());
        var store = Assert.Single(plugin.Capabilities.OfType<StoreCapability>());
        Assert.Contains(plugin.Capabilities, capability => capability is IFileReader);
        using var container = new Container();
        plugin.RegisterPluginServices(container);

        Assert.Same(store, container.ResolveMany<ILiveSource>().Distinct().Single());
        Assert.Same(store, container.Resolve<ILiveSource>(serviceKey: typeof(ILiveSource)));
        Assert.Same(store, container.Resolve<ICatalogFileSource>(serviceKey: typeof(ICatalogFileSource)));

        using var cancellation = new CancellationTokenSource();
        var folder = new CatalogItem("folder", "Store", CatalogItemKind.Folder);
        var writer = new TestWriter();
        await container.ResolveMany<ILiveSource>().Distinct().Single().RegisterAsync(folder, writer, cancellation.Token);

        var file = new CatalogItem("file", "File", CatalogItemKind.File);
        await using var stream = await container.ResolveMany<ICatalogFileSource>().Distinct().Single()
            .OpenCatalogItemAsStreamAsync(file, cancellation.Token);
        Assert.True(stream.CanRead);
        await store.UnregisterAsync(writer, cancellation.Token);

        Assert.Equal(new[] { "register", "open", "unregister" }, store.Calls);
        Assert.All(store.Tokens, token => Assert.Equal(cancellation.Token, token));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.RegisterAsync(folder, writer, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.OpenCatalogItemAsStreamAsync(file, cancellation.Token));
    }

    private sealed class TestWriter : ILiveSourceWriter
    {
        public Task UpsertAsync(CatalogItem record, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeleteAsync(string sourceRecordId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}

public sealed class StoreCapability : ILiveSource
{
    public List<string> Calls { get; } = [];
    public List<CancellationToken> Tokens { get; } = [];

    public System.Type ConfigurationModelType => typeof(TestConfiguration);

    private sealed class TestConfiguration : ILiveSourceConfigurationModel
    {
        public bool IsEnabled { get; init; } = true;
    }

    public LiveSourceType Type => LiveSourceType.InternetSource;
    public IReadOnlyCollection<string> SupportedFolderTypes { get; } = ["test.store"];

    public Task<PluginConfigurationPage?> GetFormFieldsForCreateAsync(string folderType, string? catalogPath,
        string? catalogParentId, CancellationToken cancellationToken = default) =>
        Task.FromResult<PluginConfigurationPage?>(null);

    public Task RegisterAsync(CatalogItem folder, ILiveSourceWriter writer, CancellationToken cancellationToken) =>
        RecordAsync("register", cancellationToken);

    public Task UnregisterAsync(ILiveSourceWriter writer, CancellationToken cancellationToken) =>
        RecordAsync("unregister", cancellationToken);

    public async Task<Stream> OpenCatalogItemAsStreamAsync(CatalogItem file, CancellationToken cancellationToken = default)
    {
        await RecordAsync("open", cancellationToken);
        return new MemoryStream();
    }

    private Task RecordAsync(string operation, CancellationToken token)
    {
        if (token.IsCancellationRequested)
        {
            return Task.FromCanceled(token);
        }

        Calls.Add(operation);
        Tokens.Add(token);
        return Task.CompletedTask;
    }
}
