using SkyCD.App.DependencyInjection.Registrators;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;

using SkyCD.SDK.UI.Configuration;
using SkyCD.SDK.Sources;
using SkyCD.SDK.Sources.Live;
using SkyCD.SDK.Sources.Live.Configuration;
using SkyCD.SDK.FileFormats.Reading;
using SkyCD.Plugin.Runtime.Factories;
using Xunit;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.Core.Tests;

public sealed class StoreCapabilityTests
{
    [Fact]
    public async Task DiscoveredCapabilities_RegisterSameInstanceAndExecuteThroughContracts()
    {
        // The implementation lives in a different assembly from the SDK contracts.
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(Assembly.GetExecutingAssembly());
        var store = Assert.Single(plugin.Capabilities.OfType<StoreCapability>());
        Assert.Contains(plugin.Capabilities, capability => capability is IFileReaderCapability);
        using var container = new Container();
        PluginServiceRegistrator.RegisterCapabilities(container, plugin);

        Assert.Same(store, container.ResolveMany<ILiveSourceCapability>().Distinct().Single());
        Assert.Same(store, container.Resolve<ILiveSourceCapability>(serviceKey: typeof(ILiveSourceCapability)));
        Assert.Same(store, container.Resolve<ICatalogFileSourceCapability>(serviceKey: typeof(ICatalogFileSourceCapability)));

        using var cancellation = new CancellationTokenSource();
        var folder = new CatalogItem("folder", "Store", CatalogItemKind.Folder);
        await container.ResolveMany<ILiveSourceCapability>().Distinct().Single().RegisterAsync(folder, cancellation.Token);

        var file = new CatalogItem("file", "File", CatalogItemKind.File);
        await using var stream = await container.ResolveMany<ICatalogFileSourceCapability>().Distinct().Single()
            .OpenCatalogItemAsStreamAsync(file, cancellation.Token);
        Assert.True(stream.CanRead);
        await store.UnregisterAsync(folder.Id, cancellation.Token);

        Assert.Equal(new[] { "register", "open", "unregister" }, store.Calls);
        Assert.All(store.Tokens, token => Assert.Equal(cancellation.Token, token));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.RegisterAsync(folder, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.OpenCatalogItemAsStreamAsync(file, cancellation.Token));
    }

}

public sealed class StoreCapability : IInternetSourceCapability
{
    public List<string> Calls { get; } = [];
    public List<CancellationToken> Tokens { get; } = [];

    public System.Type ConfigurationModelType => typeof(TestConfiguration);

    private sealed class TestConfiguration : ILiveSourceConfigurationModel
    {
        public bool IsEnabled { get; init; } = true;
    }

    public IReadOnlyCollection<string> SupportedFolderTypes { get; } = ["test.store"];

    public Task<ILiveSourceConfigurationArea> CreateConfigurationAreaAsync(string folderType, string? catalogPath,
            string? catalogParentId, ILiveSourceConfigurationModel? initialConfiguration, CancellationToken cancellationToken = default) =>
            Task.FromResult<ILiveSourceConfigurationArea>(new SkyCD.TestSupport.TestLiveSourceArea(() => new object(), initialConfiguration ?? new TestConfiguration()));

    public Task RegisterAsync(CatalogItem folder, CancellationToken cancellationToken) =>
        RecordAsync("register", cancellationToken);

    public Task UnregisterAsync(string folderId, CancellationToken cancellationToken) =>
        RecordAsync("unregister", cancellationToken);

    public async Task<Stream> OpenCatalogItemAsStreamAsync(CatalogItem file, CancellationToken cancellationToken = default)
    {
        await RecordAsync("open", cancellationToken);
        return new MemoryStream();
    }

    public async Task<bool> ExistsAsync(CatalogItem item, CancellationToken cancellationToken = default)
    {
        await RecordAsync("exists", cancellationToken);
        return true;
    }

    public Task DownloadAsync(CatalogItem item, Stream destination, CancellationToken cancellationToken = default) =>
        RecordAsync("download", cancellationToken);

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
