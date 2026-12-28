using SkyCD.Presentation.UserInterfaceCommands.View;
using SkyCD.Presentation.UserInterfaceCommands.File;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.UserInterfaceCommands.Edit;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.UI;
using SkyCD.SDK.UI.Menu;
using SkyCD.SDK.UI.Toolbars;
using Xunit;
using SkyCD.Presentation.Menus;

namespace SkyCD.App.Tests;

public sealed class BuiltInToolbarTests
{
    [Fact]
    public void BuiltInMenuItems_ImplementTheSharedSdkContract()
    {
        var menuItemTypes = typeof(IBuiltInMenuItem).Assembly.GetTypes()
            .Where(type => type.IsClass && !type.IsAbstract && typeof(IBuiltInMenuItem).IsAssignableFrom(type));

        Assert.NotEmpty(menuItemTypes);
        Assert.All(menuItemTypes, type => Assert.True(typeof(IUserInterfaceCommand).IsAssignableFrom(type), type.FullName));
    }

    [Fact]
    public async Task ToolbarButtons_UseTheSdkContractAndStayInTheirCatalogScope()
    {
        using var first = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        using var second = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        IToolbar toolbar = first.BuiltInFileToolbar;
        var add = Assert.Single(toolbar.Buttons, button => button.CommandId == AddCatalogItemCommand.Id);
        var shared = Assert.IsAssignableFrom<IUserInterfaceCommand>(add);
        Assert.Same(first.ResolveMenuAction<AddCatalogItemCommand>(), shared);
        var menu = (IMenuItem)shared;
        Assert.Equal(menu.CommandId, add.CommandId);
        Assert.Equal(menu.Title, add.Title);
        Assert.Equal(menu.Description, add.Description);
        Assert.Same(menu.Icon, add.Icon);
        Assert.Null(Assert.Single(first.EditMenuItems, item => ReferenceEquals(item.BuiltInItem, shared)).Icon);
        Assert.NotEmpty(add.Icon);
        Assert.DoesNotContain(toolbar.Buttons, button => button.CommandId == "skycd.about");
        var addCommand = Assert.IsAssignableFrom<IAsyncRelayCommand>(
            first.ToolbarCommands().Single(button => button.Button.CommandId == add.CommandId).Command);
        using var catalog = new MenuCatalogSnapshot(() => [], null);
        var firstRequests = 0;
        var secondRequests = 0;
        first.AddToListRequested += (_, _) => firstRequests++;
        second.AddToListRequested += (_, _) => secondRequests++;

        Assert.Equal(MainWindowViewModel.FileToolbarId, toolbar.Id);
        Assert.Equal(toolbar.Buttons.Count, toolbar.Buttons.Select(button => button.CommandId).Distinct().Count());
        Assert.NotSame(add, second.BuiltInFileToolbar.Buttons.Single(button => button.CommandId == add.CommandId));
        Assert.True(await add.IsEnabledAsync(catalog));
        await add.ExecuteAsync(catalog, CancellationToken.None);
        await addCommand.ExecuteAsync(null);

        Assert.Equal(2, firstRequests);
        Assert.Equal(0, secondRequests);
    }

    [Fact]
    public void FileToolbar_RoundTripsSharedCommandIds()
    {
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        catalog.LoadToolbarLayout(
        [
            ToolbarItemDocument.Command(ShowTilesCommand.Id),
            ToolbarItemDocument.Separator(),
            ToolbarItemDocument.Command(SaveCatalogCommand.Id)
        ]);

        var options = new AppOptionsDocument();
        catalog.SaveToolbarSettings(options);

        Assert.NotNull(options.Toolbar);
        Assert.Collection(options.Toolbar,
            entry => Assert.Equal(ShowTilesCommand.Id, entry.CommandId),
            entry => Assert.Equal(ToolbarItemDocument.SeparatorKind, entry.Kind),
            entry => Assert.Equal(SaveCatalogCommand.Id, entry.CommandId));
    }

    [Fact]
    public async Task FileToolbar_UpdatesSaveEligibilityAndRunsTheFindToggle()
    {
        using var catalog = MainWindowViewModel.CreateForInMemoryCatalog(TestCatalogEntries.Default());
        var toolbar = catalog.ToolbarCommands();
        var save = toolbar.Single(button => button.Button.CommandId == SaveCatalogCommand.Id).Command;
        var find = Assert.IsAssignableFrom<IAsyncRelayCommand>(
            toolbar.Single(button => button.Button.CommandId == FindCatalogItemsCommand.Id).Command);
        var saveCanExecuteChanged = 0;
        save.CanExecuteChanged += (_, _) => saveCanExecuteChanged++;

        Assert.False(save.CanExecute(null));
        catalog.IsDirtyDocument = true;
        Assert.True(save.CanExecute(null));
        Assert.True(saveCanExecuteChanged > 0);

        await find.ExecuteAsync(null);
        Assert.True(catalog.IsQuickFilterOpen);
        await find.ExecuteAsync(null);
        Assert.False(catalog.IsQuickFilterOpen);
    }
}
