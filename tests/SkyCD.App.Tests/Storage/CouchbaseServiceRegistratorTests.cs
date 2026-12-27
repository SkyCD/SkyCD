using System.IO;
using SkyCD.TestSupport;
using DryIoc;
using SkyCD.App.DependencyInjection.Registrators;
using SkyCD.Database.CouchbaseLite;
using Xunit;

namespace SkyCD.App.Tests;

public class CouchbaseServiceRegistratorTests
{
    [Fact]
    public void TestRegistration_IsolatesDatabasesBetweenContainers()
    {
        using var first = new Container();
        using var second = new Container();
        HostDatabaseSetup.RegisterServices(first);
        HostDatabaseSetup.RegisterServices(second);

        Assert.NotEqual(first.Resolve<DatabaseManager>().GetDatabase().Path,
            second.Resolve<DatabaseManager>().GetDatabase().Path);
    }

    [Fact]
    public void CouchbaseServiceRegistrator_UsesTheKeyedDatabaseDirectory()
    {
        using var sandbox = new AppDataSandbox();
        using var container = new Container();
        container.RegisterInstance(sandbox.DatabaseDirectory, serviceKey: "config.database.directory");
        new CouchbaseServiceRegistrator().RegisterServices(container);

        Assert.Equal(sandbox.DatabaseDirectory, container.Resolve<string>(serviceKey: "config.database.directory"));
        Assert.NotNull(container.Resolve<DatabaseManager>().GetDatabase());
        Assert.True(Directory.Exists(Path.Combine(sandbox.DatabaseDirectory, "default.cblite2")));
    }

    [Fact]
    public void CouchbaseServiceRegistrator_RegistersManagers()
    {
        using var provider = new Container();
        HostDatabaseSetup.RegisterServices(provider);

        var databaseManager = provider.Resolve<DatabaseManager>(ifUnresolved: IfUnresolved.ReturnDefault);
        var repositoryManager = provider.Resolve<RepositoryManager>(ifUnresolved: IfUnresolved.ReturnDefault);

        Assert.NotNull(databaseManager);
        Assert.NotNull(repositoryManager);
    }
}
