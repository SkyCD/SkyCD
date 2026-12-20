using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using SkyCD.Plugin.Host.Catalog;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Catalog.Exceptions;
using SkyCD.SDK.Models;
using SkyCD.App.StatusBar;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class DesktopStatusBarServiceTests
{
    [Fact]
    public void UserInterfaceServiceExposesLiveDetailsColumnsAndSharesTheStatusBar()
    {
        using var vm = MainWindowViewModel.CreateForInMemoryCatalog([]);
        var status = new DesktopStatusBarService();
        var ui = new App.UserInterfaceService("fixture", () => vm, status, () => null);
        Assert.Empty(ui.AvailableDetailsColumns);
        var visible = new Column("visible", true, [CatalogComparisonMethod.Equals]);
        var hidden = new Column("search-only", false, [CatalogComparisonMethod.IsPresent]);
        var displayOnly = new Column("display-only", true, []);
        vm.RefreshCatalogFeatureServices(new CatalogFeatureExtensionManager([new Feature([visible, hidden, displayOnly])]));
        Assert.Equal(["visible", "search-only"], ui.AvailableDetailsColumns.Select(column => column.Key));

        using (ui.ShowStatusMessage("Plugin message"))
        using (var progress = ui.ShowStatusProgressBar(10, "Working"))
        {
            progress.Report(4);
            Assert.Equal(("Plugin message", 4d, 10d, "Working"), status.GetDisplay());
        }

        Assert.Null(status.GetDisplay().Text);
        vm.RefreshCatalogFeatureServices(new CatalogFeatureExtensionManager([]));
        Assert.Empty(ui.AvailableDetailsColumns);
    }

    private sealed record Column(string Key, bool IsVisibleInDetails,
        IReadOnlyCollection<CatalogComparisonMethod> SupportedExpressions) : IDetailsColumn
    {
        public string Title => Key;
        public int Order => 0;
        public string? GetValue(CatalogItem item) => null;
        public Expression<Func<CatalogItem, bool>> BuildFilter(CatalogComparisonMethod comparisonMethod, string searchTerm) =>
            throw new UnsupportedCatalogComparisonException(comparisonMethod);
    }

    private sealed class Feature(IReadOnlyList<IDetailsColumn> columns) : ICatalogFeaturePluginCapability
    {
        public event EventHandler? DataChanged { add { } remove { } }
        public IReadOnlyCollection<ICatalogItemDecoration> CatalogItemDecorations => [];
        public IReadOnlyList<IDetailsColumn> DetailsColumns => columns;
    }

    [Fact]
    public void TextScopesRestoreThePreviousDisplay()
    {
        var service = new DesktopStatusBarService();
        using var first = service.ShowMessage("First");
        using var second = service.ShowMessage("Second");

        Assert.Equal("Second", service.GetDisplay().Text);

        second.Dispose();
        Assert.Equal("First", service.GetDisplay().Text);

        first.Dispose();
        Assert.Null(service.GetDisplay().Text);
    }

    [Fact]
    public void ProgressScopesRestoreThePreviousProgress()
    {
        var service = new DesktopStatusBarService();
        using var first = service.ShowProgress(80, "Scanning");
        first.Report(25);
        using var second = service.ShowProgress(50, "Exporting");
        second.Report(45);

        Assert.Equal((45d, 50d, "Exporting"), (service.GetDisplay().Progress, service.GetDisplay().Maximum, service.GetDisplay().ProgressText));
        second.Dispose();

        Assert.Equal((25d, 80d, "Scanning"), (service.GetDisplay().Progress, service.GetDisplay().Maximum, service.GetDisplay().ProgressText));
        first.Dispose();
        first.Report(1);
        Assert.Null(service.GetDisplay().Progress);
    }

    [Fact]
    public void IndeterminateProgressIgnoresReports()
    {
        var service = new DesktopStatusBarService();
        using var progress = service.ShowProgress(text: "Connecting");
        progress.Report(200);

        Assert.Equal(0d, service.GetDisplay().Progress);
        Assert.Null(service.GetDisplay().Maximum);
    }

    [Fact]
    public void ProgressRejectsInvalidMaximumAndOutOfRangeReports()
    {
        var service = new DesktopStatusBarService();
        Assert.Throws<ArgumentOutOfRangeException>(() => service.ShowProgress(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => service.ShowProgress(double.PositiveInfinity));

        using var progress = service.ShowProgress(10);
        Assert.Throws<ArgumentOutOfRangeException>(() => progress.Report(11));
    }
}
