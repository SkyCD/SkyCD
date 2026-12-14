using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using SkyCD.Couchbase;
using SkyCD.Couchbase.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.Metadata.Ai;
using SkyCD.Presentation.MediaCache;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.ArtificialIntelligence;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class AiMetadataPluginIntegrationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FolderImportDescribesExplicitOriginalsThroughTheSelectedService(bool enabled)
    {
        using var sandbox = new AppDataSandbox();
        using var workspace = new TestWorkspace();
        workspace.CreateFile("first.txt", "first test file");
        workspace.CreateFile("second.txt", "second test file");
        using var provider = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(provider);
        var repositories = provider.Resolve<RepositoryManager>();
        var catalog = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        foreach (var entry in catalog.CreateDefaultEntries())
            catalog.Save(entry.Id, entry);

        using var viewModel = new MainWindowViewModel(repositories);
        var capability = new AiMetadataPlugin();
        var service = new RecordingService();
        capability.InitializeAIServices(service);
        capability.ApplySettings(new Dictionary<string, string?> { ["service"] = enabled ? service.Id : null });
        viewModel.RefreshDescriptionServices(new DescriptionExtensionManager([capability]));
        var scanner = new FolderCatalogScanner();
        var options = new FolderScanOptions(workspace.Root, TargetParentId: "library");

        await viewModel.AddImportedDocumentsAsync(scanner.Scan(options));

        var files = catalog.GetAll().Where(entry => entry.Name is "first.txt" or "second.txt").ToArray();
        Assert.Equal(2, files.Length);
        Assert.Equal(enabled ? 2 : 0, service.Requests.Count);
        if (enabled)
        {
            Assert.Contains(service.Requests, input => input.Contains("first test file", StringComparison.Ordinal));
            Assert.Contains(service.Requests, input => input.Contains("second test file", StringComparison.Ordinal));
            Assert.All(service.Requests, input => Assert.DoesNotContain(workspace.Root, input, StringComparison.Ordinal));
        }

        var descriptions = new AiDescriptionService(catalog, viewModel.MediaCache);
        Assert.Equal(enabled ? "A test description" : null,
            descriptions.Read(files.Single(file => file.Name == "first.txt").Id).Text);
        Assert.DoesNotContain(viewModel.MediaCache.GetRecordsForEntry(files.Single(file => file.Name == "second.txt").Id),
            CatalogDescriptionService.IsGeneratedDescriptionRecord);

        await viewModel.AddImportedDocumentsAsync(scanner.Scan(options));

        Assert.Equal(enabled ? 2 : 0, service.Requests.Count);
    }

    private sealed class RecordingService : IArtifactIntelligentServicesProvider, IAIService
    {
        public ConcurrentBag<string> Requests { get; } = new();

        public IReadOnlyList<IAIService> AvailableAIServiceProviders => [this];

        public string Id => "test/model";
        public string Name => "Test service";
        public string Model => "test";
        public AIReasoningLevel Reasoning => AIReasoningLevel.None;
        public bool? IsThinking => null;
        public long ContextWindow => 0;
        public byte[] Icon => [];
        public string ProcessingDestination => "local-inference";
        public IReadOnlyList<string> AttachmentMediaTypes => [];

        public Task<AIResponse> AskAsync(string text, string? instructions = null, AttachedFile[]? files = null,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(text);
            if (text.Contains("second test file", StringComparison.Ordinal))
                throw new AiGenerationException(AiFailureKind.RequestRejected, "test service failed");

            return Task.FromResult(new AIResponse("A test description"));
        }
    }
}
