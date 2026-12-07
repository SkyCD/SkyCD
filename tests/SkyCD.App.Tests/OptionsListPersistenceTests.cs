using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Feature.Loans;
using SkyCD.Presentation.Catalog;
using SkyCD.SDK.Capabilities.Catalog;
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
            var (statuses, rules, mimeTypes) = OpenLists(database);

            Assert.Empty(statuses.GetAll());
            Assert.Empty(rules.GetAll());
            Assert.Empty(mimeTypes.GetAll());

            statuses.EnsureDefaultStatuses();
            rules.EnsureDefaultRules();
            mimeTypes.EnsureDefaultEntries();

            Assert.NotEmpty(statuses.GetOrdered());
            Assert.NotEmpty(rules.GetOrdered());
            Assert.NotEmpty(mimeTypes.GetOrdered());

            statuses.ReplaceAll([]);
            rules.ReplaceAll([]);
            mimeTypes.ReplaceAll([]);
        }

        using (var database = new DatabaseManager())
        {
            database.Connect("default", workspace.Root);
            var (statuses, rules, mimeTypes) = OpenLists(database);

            statuses.EnsureDefaultStatuses();
            rules.EnsureDefaultRules();
            mimeTypes.EnsureDefaultEntries();
            OpenCatalogWithLoansEnabled(database);

            Assert.Empty(statuses.GetAll());
            Assert.Empty(rules.GetAll());
            Assert.Empty(mimeTypes.GetAll());

            statuses.ReplaceAll(statuses.CreateDefaultEntries());
            rules.ReplaceAll(rules.CreateDefaultEntries());
            mimeTypes.ReplaceAll(mimeTypes.CreateDefaultEntries());
        }

        using (var database = new DatabaseManager())
        {
            database.Connect("default", workspace.Root);
            var (statuses, rules, mimeTypes) = OpenLists(database);

            Assert.Equal(statuses.CreateDefaultEntries().Count, statuses.GetOrdered().Count);
            Assert.Equal(rules.CreateDefaultEntries().Count, rules.GetOrdered().Count);
            Assert.Equal(mimeTypes.CreateDefaultEntries().Count, mimeTypes.GetOrdered().Count);

            OpenCatalogWithLoansEnabled(database);
            Assert.Contains(statuses.GetOrdered(), status => status.Id == "status-loaned-out");
        }
    }

    private static void OpenCatalogWithLoansEnabled(DatabaseManager database)
    {
        var repositories = new RepositoryManager(database);
        var catalog = (CatalogDocumentRepository)repositories.For<CatalogDocument>();
        var state = new OpenCatalogState();
        state.Attach(catalog);
        var plugin = new LoansPlugin(TestHostDialogService.Instance);
        plugin.InitializeCatalogRepository(state);
        plugin.OnCatalogLifecycle(CatalogLifecycle.Opened, state.Path);
    }

    private static (StatusVariantDocumentRepository Statuses, ScanExclusionRuleDocumentRepository Rules,
        AiScanExclusionDocumentRepository MimeTypes) OpenLists(DatabaseManager database)
    {
        var repositories = new RepositoryManager(database);
        return (
            (StatusVariantDocumentRepository)repositories.For<StatusVariantDocument>(),
            (ScanExclusionRuleDocumentRepository)repositories.For<ScanExclusionRuleDocument>(),
            (AiScanExclusionDocumentRepository)repositories.For<AiScanExclusionDocument>());
    }
}
