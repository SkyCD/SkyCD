using System.Linq;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Feature.Locations.Views;
using SkyCD.Presentation.Catalog;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class LocationsEditorFocusTests
{
    [AvaloniaTheory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void AddMovesFocusIntoTheNewInlineEditorEvenBeyondTheRealizedRows(double scaling)
    {
        using var sandbox = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", sandbox.Root);
        var repositories = new RepositoryManager(database);
        var state = new OpenCatalogState();
        state.Attach(Assert.IsType<CatalogDocumentRepository>(repositories.For<CatalogDocument>()));
        using var api = new LocationApiAdapter(state);
        for (var index = 0; index < 30; index++)
        {
            api.CreateLocation($"Shelf {index}");
        }

        var vm = new LocationsManagerViewModel(api);
        var view = new LocationsView { DataContext = vm };
        var window = new Window { Width = 600, Height = 300, Content = view };
        window.Show();
        try
        {
            window.SetRenderScaling(scaling);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(scaling, window.RenderScaling);
            var add = Assert.Single(view.GetVisualDescendants().OfType<Button>(), button => Equals(button.Content, "+"));
            Assert.True(add.Focus());
            ControlAutomationPeer.CreatePeerForElement(add).GetProvider<IInvokeProvider>()!.Invoke();
            Dispatcher.UIThread.RunJobs();

            var editor = Assert.IsType<TextBox>(window.FocusManager?.GetFocusedElement());
            Assert.Same(vm.SelectedLocation, editor.DataContext);
            Assert.True(vm.SelectedLocation!.IsEditing);
            window.KeyTextInput("New shelf");
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("New shelf", vm.SelectedLocation.EditName);
        }
        finally
        {
            window.Close();
        }
    }
}
