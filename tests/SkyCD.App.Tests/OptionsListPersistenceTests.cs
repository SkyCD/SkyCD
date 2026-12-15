using SkyCD.Database.CouchbaseLite;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Feature.Loans;
using SkyCD.Presentation.Catalog;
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
            OpenCatalogWithLoansEnabled(database);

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

            OpenCatalogWithLoansEnabled(database);
            Assert.Contains(statuses.GetOrdered(), status => status.Id == "status-loaned-out");
        }
    }

    private static void OpenCatalogWithLoansEnabled(DatabaseManager database)
    {
        var repositories = new RepositoryManager(database);
        var catalog = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        var state = new OpenCatalogState();
        var plugin = new LoansPlugin(TestUserConfigurationService.Instance);
        plugin.InitializeCatalogRepository(state);
        state.Attach(catalog);
    }

    private static (StatusVariantDocumentRepository Statuses, ScanExclusionRuleDocumentRepository Rules) OpenLists(DatabaseManager database)
    {
        var repositories = new RepositoryManager(database);
        return (
            (StatusVariantDocumentRepository)repositories.For<StatusVariantDocument>(),
            (ScanExclusionRuleDocumentRepository)repositories.For<ScanExclusionRuleDocument>());
    }
}
