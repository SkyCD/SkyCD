using System;
using System.IO;
using System.Threading.Tasks;
using DryIoc;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.App.Marketplace;
using SkyCD.Core.Plugins.Installation;
using SkyCD.Core.Versioning;
using SkyCD.Couchbase;
using SkyCD.Couchbase.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Runtime.Installation;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class ConfiguredPluginInstallerTests : IDisposable
{
    private readonly AppDataSandbox sandbox = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InstallCreatesConfiguredFolderOrReportsWhyItCannot(bool blockedByFile)
    {
        using var container = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(container);
        var repository = (AppOptionsDocumentRepository)container.Resolve<RepositoryManager>()
            .For<AppOptionsDocument>();
        var parent = Path.Combine(sandbox.Root, "custom");
        var destination = Path.Combine(parent, "plugins");
        if (blockedByFile)
        {
            File.WriteAllText(parent, "blocks folder creation");
        }

        var options = repository.GetOrCreateAppOptions();
        options.PluginPath = destination;
        repository.Save(AppOptionsDocument.DocumentId, options);
        var installer = new ConfiguredPluginInstaller(repository, new HostVersionProvider(),
            NullLogger<PluginInstallService>.Instance);

        // An invalid version stops the package before any network request.
        var result = await installer.StageInstallAsync(new PluginPackageRequest(
            "https://example.invalid/v3/index.json", "SkyCD.Plugin.Feature.Test", "invalid"));

        Assert.False(result.IsSuccess);
        if (blockedByFile)
        {
            Assert.Equal(PluginInstallFailureReason.DestinationUnavailable, result.FailureReason);
            Assert.Contains(destination, result.Message ?? string.Empty, StringComparison.Ordinal);
            Assert.False(Directory.Exists(destination));
        }
        else
        {
            Assert.True(Directory.Exists(destination));
            Assert.Equal(PluginInstallFailureReason.PackageIdentityMismatch, result.FailureReason);
        }
    }

    public void Dispose() => sandbox.Dispose();
}
