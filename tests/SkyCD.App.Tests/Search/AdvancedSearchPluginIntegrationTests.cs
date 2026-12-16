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
    [Fact]
    public async Task AdvancedFind_RequiresAnEnabledPluginAndRoutesResultsBackToTheCatalog()
    {
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument { Id = "left", Name = "Left", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "right", Name = "Right", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "target", ParentId = "right", Name = "Target.txt", Type = CatalogDocumentType.File }
        ]);
        catalog.SelectedTreeNode = catalog.TreeNodes[0];

        var command = catalog.AdvancedFindCatalogCommand;
        Assert.False(command.CanExecute(null));

        var plugin = new SearchModal();
        catalog.RefreshPluginModalServices(new ModalExtensionManager([plugin]));
        Assert.True(command.CanExecute(null));
        await command.ExecuteAsync(null);

        Assert.Equal("Left", plugin.OriginalScope);
        Assert.Equal("right", catalog.SelectedTreeNode?.Key);
        Assert.Equal("target", catalog.SelectedBrowserItem?.Id);

        catalog.RefreshPluginModalServices(new ModalExtensionManager([]));
        Assert.False(command.CanExecute(null));
    }

    private sealed class SearchModal : IModalPluginCapability
    {
        public string? OriginalScope { get; private set; }

        public ModalDescriptor Modal { get; } = new(IAdvancedSearchSession.ModalId, "Advanced Search", 760, 580,
            InputContract: new ModalPayloadContract(IAdvancedSearchSession.ModalId, true));

        public async Task<ModalOpenResult> OpenModalAsync(ModalOpenRequest request, CancellationToken cancellationToken = default)
        {
            var session = Assert.IsAssignableFrom<IAdvancedSearchSession>(request.Input?.Value);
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
