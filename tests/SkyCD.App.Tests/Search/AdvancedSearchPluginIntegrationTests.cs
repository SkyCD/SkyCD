using System.Threading;
using System.Threading.Tasks;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Plugin.Host.Modal;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Catalog.Search;
using SkyCD.SDK.Capabilities.Modal;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class AdvancedSearchPluginIntegrationTests
{
    [Theory]
    [InlineData(CatalogDocumentType.File)]
    [InlineData(CatalogDocumentType.Folder)]
    public async Task AdvancedFind_RequiresAnEnabledPluginAndSelectsTheResultInItsParent(CatalogDocumentType targetType)
    {
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument { Id = "left", Name = "Left", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "right", Name = "Right", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "target", ParentId = "right", Name = "Target.txt", Type = targetType }
        ]);
        catalog.SelectedTreeNode = catalog.TreeNodes[0];

        var command = catalog.AdvancedFindCatalogCommand;
        Assert.False(command.CanExecute(null));

        catalog.SearchWholeCatalog = true;
        catalog.QuickFindQuery = "other";
        var plugin = new SearchModal(() => catalog.CreateAdvancedSearchSession());
        catalog.RefreshPluginModalServices(new ModalExtensionManager([plugin]));
        Assert.True(command.CanExecute(null));
        await command.ExecuteAsync(null);

        Assert.Equal("Left", plugin.OriginalScope);
        Assert.Equal("right", catalog.SelectedTreeNode?.Key);
        Assert.Equal("target", catalog.SelectedBrowserItem?.Id);
        Assert.Same(catalog.SelectedBrowserItem, Assert.Single(catalog.VisibleBrowserItems));
        Assert.False(catalog.SearchWholeCatalog);

        catalog.RefreshPluginModalServices(new ModalExtensionManager([]));
        Assert.False(command.CanExecute(null));
    }

    private sealed class SearchModal(System.Func<ICatalogSearchSession> openSession) : IModalPluginCapability
    {
        public string? OriginalScope { get; private set; }

        public ModalDescriptor Modal { get; } = new("skycd.advanced-search", "Advanced Search", 760, 580);

        public async Task<ModalOpenResult> OpenModalAsync(ModalOpenRequest request, CancellationToken cancellationToken = default)
        {
            Assert.Null(request.Input);
            var session = openSession();
            OriginalScope = session.GetSubtreeLabel(session.SubtreeId);
            var results = await session.SearchAsync(new AdvancedCatalogQuery
            {
                Root = new CatalogQueryGroup
                {
                    Predicates =
                    [
                        new AdvancedCatalogPredicate
                        {
                            Field = AdvancedCatalogField.Name, Operator = AdvancedCatalogOperator.Contains, Value = "target"
                        }
                    ]
                }
            }, cancellationToken);
            session.Navigate(Assert.Single(results).Id);
            return new ModalOpenResult { Success = true };
        }
    }
}
