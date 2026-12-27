using System;
using System.IO;
using SkyCD.Core.Catalog.Scope;
using DryIoc;
using SkyCD.Core.Storage;
using SkyCD.SDK.Database.ActionLog;
using SkyCD.Database.CouchbaseLite;

using FsDirectory = SkyCD.IO.FileSystem.Directory;

namespace SkyCD.App.DependencyInjection.Registrators;

public sealed class CouchbaseServiceRegistrator
{
    private const string AppDirectoryName = "SkyCD";
    private const string DefaultDatabaseName = "default";
    internal const string DatabaseDirectoryKey = "config.database.directory";
    public static string RecoveryLocationFile => Path.Combine(AppContext.BaseDirectory, "skycd-database-location.txt");

    public void RegisterServices(IRegistrator registrator)
    {
        registrator.RegisterDelegate<IActionLogCollection>(static resolver =>
            new ActionLogCollection(resolver.Resolve<DatabaseManager>().GetDatabase()), Reuse.Singleton);
        registrator.RegisterDelegate<string>(ResolveDatabaseDirectory, Reuse.Singleton,
            serviceKey: DatabaseDirectoryKey, ifAlreadyRegistered: IfAlreadyRegistered.Keep);
        registrator.RegisterDelegate<CatalogCollectionLease>(static resolver =>
            CatalogCollectionLease.Acquire(resolver.Resolve<string>(serviceKey: DatabaseDirectoryKey)), Reuse.Singleton);
        registrator.RegisterDelegate<DatabaseManager>(static resolver =>
        {
            var manager = new DatabaseManager();
            var lease = resolver.Resolve<CatalogCollectionLease>();
            var databaseDirectory = lease.DatabaseDirectory;

            Directory.CreateDirectory(databaseDirectory);
            RemoveEmptyDatabaseBundle(databaseDirectory);
            var database = manager.Connect(DefaultDatabaseName, databaseDirectory);
            try
            {
                lease.Initialize(database);
                return manager;
            }
            catch
            {
                manager.Dispose();
                throw;
            }
        }, Reuse.Singleton);
        registrator.RegisterDelegate<RepositoryManager>(static resolver => new RepositoryManager(
            resolver.Resolve<DatabaseManager>(), null,
            CatalogCollectionNames.ForCatalog(resolver.Resolve<CatalogCollectionLease>().Prefix)), Reuse.Singleton);
    }

    private static void RemoveEmptyDatabaseBundle(string databaseDirectory)
    {
        var bundlePath = Path.Combine(databaseDirectory, DefaultDatabaseName + ".cblite2");
        // Couchbase Lite creates the bundle itself and rejects an existing empty directory.
        FsDirectory.TryDeleteEmpty(bundlePath);
    }

    private static string ResolveDatabaseDirectory()
    {
        if (File.Exists(RecoveryLocationFile))
        {
            var path = File.ReadAllText(RecoveryLocationFile).Trim();
            if (!string.IsNullOrWhiteSpace(path)) return path;
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            AppDirectoryName);
    }
}
