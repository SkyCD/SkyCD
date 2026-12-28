using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class CatalogNavigationTests
{
    [Theory]
    [InlineData(CatalogDocumentType.File)]
    [InlineData(CatalogDocumentType.Folder)]
    public void SelectCatalogItem_SelectsTheResultInItsParent(CatalogDocumentType targetType)
    {
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog(
        [
            new CatalogDocument { Id = "left", Name = "Left", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "right", Name = "Right", Type = CatalogDocumentType.Folder },
            new CatalogDocument { Id = "target", ParentId = "right", Name = "Target.txt", Type = targetType }
        ]);
        catalog.SelectedTreeNode = catalog.TreeNodes[0];

        catalog.SearchWholeCatalog = true;
        catalog.QuickFindQuery = "other";

        Assert.True(catalog.SelectCatalogItem("target"));

        Assert.Equal("right", catalog.SelectedTreeNode?.Key);
        Assert.Equal("target", catalog.SelectedBrowserItem?.Id);
        Assert.Same(catalog.SelectedBrowserItem, Assert.Single(catalog.VisibleBrowserItems));
        Assert.False(catalog.SearchWholeCatalog);
    }
}
