using System;
using DryIoc;
using SkyCD.Core.DependencyInjection;
using SkyCD.Database.CouchbaseLite;
using Xunit;

namespace SkyCD.App.Tests;

public class CouchbaseServiceRegistratorTests
{
    [Fact]
    public void CouchbaseServiceRegistrator_IsolatesDefaultDatabasesBetweenTestContainers()
    {
        var previousDirectory = Environment.GetEnvironmentVariable("SKYCD_DATABASE_DIRECTORY");
        try
        {
            Environment.SetEnvironmentVariable("SKYCD_DATABASE_DIRECTORY", null);
            using var first = new Container();
            using var second = new Container();
            new CouchbaseServiceRegistrator().RegisterServices(first);
            new CouchbaseServiceRegistrator().RegisterServices(second);

            Assert.NotEqual(first.Resolve<DatabaseManager>().GetDatabase().Path,
                second.Resolve<DatabaseManager>().GetDatabase().Path);
        }
        finally
        {
            Environment.SetEnvironmentVariable("SKYCD_DATABASE_DIRECTORY", previousDirectory);
        }
    }

    [Fact]
    public void CouchbaseServiceRegistrator_RegistersManagers()
    {
        using var provider = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(provider);

        var databaseManager = provider.Resolve<DatabaseManager>(ifUnresolved: IfUnresolved.ReturnDefault);
        var repositoryManager = provider.Resolve<RepositoryManager>(ifUnresolved: IfUnresolved.ReturnDefault);

        Assert.NotNull(databaseManager);
        Assert.NotNull(repositoryManager);
    }
}
