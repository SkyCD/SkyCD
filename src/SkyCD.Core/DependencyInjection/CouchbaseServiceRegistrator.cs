using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using DryIoc;
using SkyCD.Core.Catalog;
using SkyCD.Core.Storage;
using SkyCD.SDK.Database.ActionLog;
using SkyCD.Database.CouchbaseLite;

namespace SkyCD.Core.DependencyInjection;

public sealed class CouchbaseServiceRegistrator
{
    private const string AppDirectoryName = "SkyCD";
    private const string DefaultDatabaseName = "default";
    private const string DatabaseDirectoryEnvironmentVariable = "SKYCD_DATABASE_DIRECTORY";
    public static string RecoveryLocationFile => Path.Combine(AppContext.BaseDirectory, "skycd-database-location.txt");

    public void RegisterServices(IRegistrator registrator)
    {
        registrator.RegisterDelegate<IActionLogCollection>(static resolver =>
            new ActionLogCollection(resolver.Resolve<DatabaseManager>().GetDatabase()), Reuse.Singleton);
        registrator.RegisterDelegate<CatalogCollectionLease>(static _ =>
            CatalogCollectionLease.Acquire(ResolveDatabaseDirectory()), Reuse.Singleton);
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
        try
        {
            if (Directory.Exists(bundlePath) &&
                (File.GetAttributes(bundlePath) & FileAttributes.ReparsePoint) == 0 &&
                !Directory.EnumerateFileSystemEntries(bundlePath).Any())
            {
                // Couchbase Lite creates the bundle itself and rejects an existing empty directory.
                Directory.Delete(bundlePath, recursive: false);
            }
        }
        catch (IOException)
        {
            // Another instance may have created or removed the database. Let Couchbase Lite open it normally.
        }
    }

    public static string ResolveDatabaseDirectory()
    {
        var configuredPath = Environment.GetEnvironmentVariable(DatabaseDirectoryEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return configuredPath.Trim();
        }

        if (IsTestHostProcess())
        {
            return Path.Combine(
                Path.GetTempPath(),
                AppDirectoryName,
                "tests",
                Process.GetCurrentProcess().Id.ToString(),
                Guid.NewGuid().ToString("N"));
        }

        if (File.Exists(RecoveryLocationFile))
        {
            var path = File.ReadAllText(RecoveryLocationFile).Trim();
            if (!string.IsNullOrWhiteSpace(path)) return path;
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            AppDirectoryName);
    }

    private static bool IsTestHostProcess()
    {
        return Process.GetCurrentProcess().ProcessName.Contains("testhost", StringComparison.OrdinalIgnoreCase) ||
               AppDomain.CurrentDomain.GetAssemblies().Any(static assembly =>
                   string.Equals(assembly.GetName().Name, "testhost", StringComparison.OrdinalIgnoreCase));
    }
}

