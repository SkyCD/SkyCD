using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Collections;
using SkyCD.Presentation.ViewModels;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class AdvancedFindSavedSearchLayoutTests
{
    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("lt")]
    public void SavedSearchPlaceholderFitsTheDefaultWindow(string language)
    {
        var localization = LocalizationService.Current;
        var originalServiceCulture = localization.CurrentCulture;
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        var originalDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
        var originalDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        using var sandbox = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", sandbox.Root);
        var repositories = new RepositoryManager(database);
        var savedSearches = new VirtualCollectionService(
            (CatalogDocumentRepository)repositories.For<CatalogDocument>(),
            (VirtualCollectionDocumentRepository)repositories.For<VirtualCollectionDocument>());
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo(language));
            using var vm = new AdvancedCatalogFindDialogViewModel(savedSearchService: savedSearches);
            var window = new AdvancedCatalogFindWindow { DataContext = vm };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                var name = window.FindControl<TextBox>("SavedSearchNameBox")!;
                Assert.True(name.IsEffectivelyVisible);
                var viewport = Assert.Single(name.GetVisualDescendants().OfType<TextPresenter>());
                using var layout = new TextLayout(name.PlaceholderText!,
                    new Typeface(name.FontFamily, name.FontStyle, name.FontWeight, name.FontStretch),
                    name.FontSize, name.Foreground);

                Assert.True(viewport.Bounds.Width >= layout.Width,
                    $"The placeholder needs {layout.Width}px but the field has {viewport.Bounds.Width}px.");
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            localization.SetCulture(originalServiceCulture);
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
            CultureInfo.DefaultThreadCurrentCulture = originalDefaultCulture;
            CultureInfo.DefaultThreadCurrentUICulture = originalDefaultUiCulture;
        }
    }
}
