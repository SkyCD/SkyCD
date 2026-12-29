using SkyCD.Presentation.Toolbars;
using SkyCD.Presentation.Icons;
using SkyCD.Core.Catalog.Scope;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using SkyCD.Presentation.Menus;

namespace SkyCD.Presentation.UserInterfaceCommands.Edit;

[ToolbarCategory(AppUiKeys.EditMenu, 8)]
internal sealed class ShowItemPropertiesCommand(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuAndToolbarCommand(ShowItemPropertiesCommand.Id, TextKeys.Properties, "Edit", localizer,
        BuiltInToolbarArtwork.Properties), IContextualMenuItem
{
    internal const string Id = "skycd.properties";

    private bool mainMenu;

    public override bool CanExecuteInMenu => catalogViewModel.IsPropertiesEnabled;
    public override string? Description => Localizer.Get("core.menu.commands.properties");
    public override string? InputGesture => mainMenu ? "Alt+Enter" : null;

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        ShowProperties(null);
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal ShowItemPropertiesCommand InMainMenu()
    {
        mainMenu = true;
        return this;
    }

    internal void ShowProperties(string? initialDetailsTabKey)
    {
        if (!catalogViewModel.IsPropertiesEnabled)
        {
            return;
        }

        if (!catalogViewModel.TryBuildPropertiesDialog(out var dialog, initialDetailsTabKey))
        {
            catalogViewModel.StatusText = Localizer.Get(TextKeys.UnknownSelectedObject);
            return;
        }

        var isTreeProperties = catalogViewModel.ActivePane == ActivePane.Tree && catalogViewModel.SelectedTreeNode is not null;
        var selectedId = isTreeProperties
            ? catalogViewModel.SelectedTreeNode?.Key
            : catalogViewModel.SelectedBrowserItem?.Id ?? catalogViewModel.SelectedTreeNode?.Key;

        InitializeSourceSettings(dialog, selectedId);
        catalogViewModel.PreparePropertiesDialog(dialog, selectedId, isTreeProperties);

        catalogViewModel.RequestPropertiesDialog(new PropertiesDialogRequestedEventArgs
        {
            Dialog = dialog,
            Complete = (accepted, comments) => CompleteDialog(dialog, accepted, comments)
        });
    }

    private static void CompleteDialog(PropertiesDialogViewModel dialog, bool accepted, string comments)
    {
        if (!accepted)
        {
            dialog.CancelTabsTransaction?.Invoke();
            return;
        }

        if (dialog.DialogAccepted)
        {
            return;
        }

        dialog.Comments = comments;
        dialog.ConfirmCommand.ExecuteAsync(null).GetAwaiter().GetResult();
    }

    private void InitializeSourceSettings(PropertiesDialogViewModel dialog, string? selectedId)
    {
        if (selectedId is not null && catalogViewModel.GetInternetSource(selectedId) is { } source)
        {
            dialog.InitializeInternetSourceSettings(InternetSourceRefreshSettings.ReadInterval(source),
                source.Properties.GetValueOrDefault(InternetSourceRefreshSettings.ErrorKey) as string);
        }
    }
}
