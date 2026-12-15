using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia.Controls;
using Couchbase.Lite;
using DryIoc;
using SkyCD.App;
using SkyCD.App.Views;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.TestSupport;
using Xunit;
using CblDatabase = Couchbase.Lite.Database;

namespace SkyCD.App.Tests;

public sealed class DatabaseRecoveryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StartupDatabaseRegistration_CreatesDatabaseWhenMissing(bool emptyBundleExists)
    {
        using var sandbox = new AppDataSandbox();
        var bundlePath = Path.Combine(sandbox.DatabaseDirectory, "default.cblite2");
        if (emptyBundleExists)
        {
            Directory.CreateDirectory(bundlePath);
        }

        using var container = new Container();
        new CouchbaseServiceRegistrator().RegisterServices(container);
        var repositories = container.Resolve<RepositoryManager>();
        var repository = (AppOptionsDocumentRepository)repositories.For<AppOptionsDocument>();

        Assert.Equal("English", repository.GetOrCreateAppOptions().Language);
        Assert.NotEmpty(Directory.EnumerateFileSystemEntries(bundlePath));
    }

    [Fact]
    public void IsDatabaseFailure_RequiresCouchbaseOrKnownDatabaseInitializationFailure()
    {
        var couchbaseFailure = CreateCouchbaseLiteException("Busy");

        Assert.True(DatabaseRecoveryWindow.IsDatabaseFailure(couchbaseFailure));
        Assert.True(DatabaseRecoveryWindow.IsDatabaseFailure(
            new IOException("Database directory is inaccessible."), databaseInitializationIsActive: true));
        Assert.True(DatabaseRecoveryWindow.IsDatabaseFailure(
            new UnauthorizedAccessException("Database directory is inaccessible."), databaseInitializationIsActive: true));
        Assert.False(DatabaseRecoveryWindow.IsDatabaseFailure(new IOException("Startup artwork is missing.")));
        Assert.False(DatabaseRecoveryWindow.IsDatabaseFailure(new UnauthorizedAccessException("Startup artwork is unreadable.")));
    }

    [Fact]
    public void StartupErrorWindow_ShowsFailureWithoutDatabaseReplacementControls()
    {
        var content = StartupErrorWindow.CreateContent(new FileNotFoundException("Startup artwork is missing."));

        Assert.Equal(2, content.Children.Count);
        Assert.All(content.Children, child => Assert.IsType<TextBlock>(child));
        Assert.Contains("Startup artwork is missing.", Assert.IsType<TextBlock>(content.Children[1]).Text,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Recreate_PreservesBackupAndRestoresOnlyExistingSource(bool sourceExists)
    {
        using var workspace = new TestWorkspace();
        var directory = workspace.CreateDirectory("database");
        var source = Path.Combine(directory, "catalog.skycd");
        if (sourceExists) File.WriteAllText(source, "test");

        using (var database = new CblDatabase("default", new DatabaseConfiguration { Directory = directory }))
        using (var collection = database.CreateCollection("settings"))
        {
            var repository = new AppOptionsDocumentRepository();
            repository.Initialize(typeof(AppOptionsDocument), "settings", collection);
            var options = repository.GetOrCreateAppOptions();
            options.LastOpenedCatalogPath = source;
            repository.Save(AppOptionsDocument.DocumentId, options);
        }

        var recovery = typeof(App).Assembly.GetType("SkyCD.App.Views.DatabaseRecovery", throwOnError: true)!;
        recovery.GetMethod("Recreate", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [directory, null]);
        // The stored path round-trips through LiteCore, which may normalize the casing of the drive or
        // temp-folder segment, so compare canonically instead of demanding byte equality.
        var expectedSource = sourceExists ? Path.GetFullPath(source) : string.Empty;

        Assert.Single(Directory.GetDirectories(directory, "default.backup-*.cblite2"));
        using var replacement = new CblDatabase("default", new DatabaseConfiguration { Directory = directory });
        using var settings = replacement.GetCollection("settings");
        using var document = settings!.GetDocument(AppOptionsDocument.DocumentId);
        Assert.Equal(expectedSource, Canonicalize(document!.GetString(nameof(AppOptionsDocument.LastOpenedCatalogPath))));
    }

    private static string? Canonicalize(string? path) =>
        string.IsNullOrEmpty(path) ? path : Path.GetFullPath(path);

    private static CouchbaseLiteException CreateCouchbaseLiteException(string errorName)
    {
        var exceptionType = typeof(CouchbaseLiteException);
        var constructor = exceptionType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(candidate => candidate.GetParameters() is [{ ParameterType: var parameterType }] && parameterType.IsEnum);
        var errorType = constructor.GetParameters()[0].ParameterType;
        var error = System.Enum.Parse(errorType, errorName);
        return (CouchbaseLiteException)constructor.Invoke([error]);
    }
}
