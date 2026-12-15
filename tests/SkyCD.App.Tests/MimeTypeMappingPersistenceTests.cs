using DryIoc;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class MimeTypeMappingPersistenceTests
{
    [Fact]
    public void AppOptionsRoundTripPreservesAddedMappingsAndRemovals()
    {
        using var sandbox = new AppDataSandbox();
        using var provider = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(provider);
        var repository = (AppOptionsDocumentRepository)provider.Resolve<RepositoryManager>().For<AppOptionsDocument>();
        var options = repository.GetOrCreateAppOptions();
        Assert.Empty(options.MimeTypeMappings);

        options.MimeTypeMappings =
        [
            new() { MimeType = "application/vnd.skycd.custom", Extensions = [".one", ".two"] },
            new() { MimeType = "image/jpeg" }
        ];
        repository.Save(AppOptionsDocument.DocumentId, options);

        var restored = repository.GetOrCreateAppOptions().MimeTypeMappings;
        Assert.Collection(restored,
            mapping =>
            {
                Assert.Equal("application/vnd.skycd.custom", mapping.MimeType);
                Assert.Equal(new[] { ".one", ".two" }, mapping.Extensions);
            },
            mapping =>
            {
                Assert.Equal("image/jpeg", mapping.MimeType);
                Assert.Empty(mapping.Extensions);
            });
    }
}
