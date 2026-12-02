using System.Linq;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Feature.Locations.Views;
using SkyCD.Presentation.Catalog;
using SkyCD.TestSupport;
using SkyCD.UI.Configuration;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class LocationsEditorFocusTests
{
    [AvaloniaTheory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void AddFocusesTheModalAndEscapeDiscardsChanges(double scaling)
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

            var dialog = Assert.IsType<LocationEditorWindow>(Assert.Single(window.OwnedWindows));
            var editor = Assert.IsType<TextBox>(dialog.FocusManager?.GetFocusedElement());
            Assert.Same(dialog.FindControl<TextBox>("NameInput"), editor);
            dialog.KeyTextInput("New shelf");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("New shelf", editor.Text);
            Assert.Equal(30, vm.Locations.Count);

            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Empty(window.OwnedWindows);
            Assert.Equal(30, api.GetLocations().Count);
            Assert.Same(add, window.FocusManager?.GetFocusedElement());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void GeographicEditorCanSaveWithOrWithoutAnAvailableMap(bool hasCoordinates, bool mapAvailable)
    {
        var owner = new Window();
        owner.Show();
        var original = hasCoordinates
            ? new LocationGeography("Vilnius", 54.6872, 25.2797)
            : new LocationGeography("Vilnius", null, null);
        LocationGeography? saved = null;
        var dialog = new LocationEditorWindow("Archive", original, (_, details) =>
        {
            saved = details;
            return null;
        }, mapAvailable ? null : () => null);

        try
        {
            _ = dialog.ShowDialog(owner);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(mapAvailable, dialog.FindControl<Control>("MapPanel")!.IsVisible);
            Assert.Equal(!mapAvailable, dialog.FindControl<TextBlock>("MapStatus")!.IsVisible);
            Assert.Equal(hasCoordinates, dialog.FindControl<Button>("OpenMapButton")!.IsVisible);
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(original, saved);
            Assert.Empty(owner.OwnedWindows);
        }
        finally
        {
            owner.Close();
        }
    }
}
