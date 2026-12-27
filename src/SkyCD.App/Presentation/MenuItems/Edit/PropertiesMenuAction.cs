using SkyCD.Core.Catalog.Scope;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class PropertiesMenuAction(ILocalizationService localizer, MainWindowViewModel window, bool mainMenu)
    : BuiltInMenuItem("skycd.properties", TextKeys.Properties, localizer)
{
    public override bool CanExecuteInMenu => window.IsPropertiesEnabled;
    public override string? Description => Localizer.Get("core.menu.commands.properties");
    public override string? InputGesture => mainMenu ? "Alt+Enter" : null;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        Run(null);
        return Task.CompletedTask;
    }
    internal void Run(string? initialDetailsTabKey)
    {
        if (!window.IsPropertiesEnabled)
        {
            return;
        }

        if (!window.TryBuildPropertiesDialog(out var dialog, initialDetailsTabKey))
        {
            window.StatusText = Localizer.Get(TextKeys.UnknownSelectedObject);
            return;
        }

        var isTreeProperties = window.ActivePane == ActivePane.Tree && window.SelectedTreeNode is not null;
        var selectedId = isTreeProperties
            ? window.SelectedTreeNode?.Key
            : window.SelectedBrowserItem?.Id ?? window.SelectedTreeNode?.Key;

        if (selectedId is not null && window.GetInternetSource(selectedId) is { } source)
        {
            dialog.InitializeInternetSourceSettings(InternetSourceRefreshSettings.ReadInterval(source),
                source.Properties.GetValueOrDefault(InternetSourceRefreshSettings.ErrorKey) as string);
        }

        window.PreparePropertiesDialog(dialog, selectedId, isTreeProperties);

        window.RequestPropertiesDialog(new PropertiesDialogRequestedEventArgs
        {
            Dialog = dialog,
            Complete = (accepted, comments) =>
            {
                if (!accepted)
                {
                    dialog.CancelTabsTransaction?.Invoke();
                    return;
                }
                if (dialog.DialogAccepted) return;
                dialog.Comments = comments;
                dialog.ConfirmCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            }
        });
    }
}
