using SkyCD.Presentation.Toolbars;
using SkyCD.Presentation.Icons;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.UserInterfaceCommands.Edit;

[ToolbarCategory(AppUiKeys.EditMenu, 6)]
internal sealed class AddCatalogItemCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(AddCatalogItemCommand.Id, TextKeys.Add, "Edit", localizer,
        BuiltInToolbarArtwork.AddItem)
{
    internal const string Id = "skycd.add";

    public override string? Description => Localizer.Get("core.menu.commands.add_item");
    public override string? InputGesture => "F2";

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        catalogViewModel.RequestAddToList();
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);
}
