using SkyCD.Core.Catalog.Persistence;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class OptionsListPersistenceTests
{
    [Fact]
    public void EmptyListsStayEmptyAfterTheDatabaseReopensUntilReset()
    {
        using var workspace = new TestWorkspace();
        using (var database = new DatabaseManager())
        {
            database.Connect("default", workspace.Root);
            var (statuses, rules) = OpenLists(database);

            Assert.Empty(statuses.GetAll());
            Assert.Empty(rules.GetAll());

            statuses.EnsureDefaultStatuses();
            rules.EnsureDefaultRules();

            Assert.NotEmpty(statuses.GetOrdered());
            Assert.NotEmpty(rules.GetOrdered());

            statuses.ReplaceAll([]);
            rules.ReplaceAll([]);
        }

        using (var database = new DatabaseManager())
        {
            database.Connect("default", workspace.Root);
            var (statuses, rules) = OpenLists(database);

            statuses.EnsureDefaultStatuses();
            rules.EnsureDefaultRules();
            OpenCatalog(database);

            Assert.Empty(statuses.GetAll());
            Assert.Empty(rules.GetAll());

            statuses.ReplaceAll(statuses.CreateDefaultEntries());
            rules.ReplaceAll(rules.CreateDefaultEntries());
        }

        using (var database = new DatabaseManager())
        {
            database.Connect("default", workspace.Root);
            var (statuses, rules) = OpenLists(database);

            Assert.Equal(statuses.CreateDefaultEntries().Count, statuses.GetOrdered().Count);
            Assert.Equal(rules.CreateDefaultEntries().Count, rules.GetOrdered().Count);

            OpenCatalog(database);
            Assert.Equal(statuses.CreateDefaultEntries().Count, statuses.GetOrdered().Count);
        }
    }

    private static void OpenCatalog(DatabaseManager database)
    {
        var repositories = new RepositoryManager(database);
        var catalog = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        using var viewModel = MainWindowViewModel.CreateForRepository(catalog);
        viewModel.AttachOpenCatalogState(new OpenCatalogState());
    }

    private static (StatusVariantDocumentRepository Statuses, ScanExclusionRuleDocumentRepository Rules) OpenLists(DatabaseManager database)
    {
        var repositories = new RepositoryManager(database);
        return (
            (StatusVariantDocumentRepository)repositories.For<StatusVariantDocument>(),
            (ScanExclusionRuleDocumentRepository)repositories.For<ScanExclusionRuleDocument>());
    }
}
