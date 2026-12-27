using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using Avalonia.Controls;

namespace SkyCD.Presentation.MenuItems.Sources;

internal sealed class KeepUpdatedMenuAction(ICommand command, string folderId, bool isChecked)
    : BuiltInMenuItem("skycd.keep-updated", command, AppUiKeys.InternetSourceKeepUpdated)
{
    public override object? Parameter => folderId;
    public override MenuItemToggleType ToggleType => MenuItemToggleType.CheckBox;
    public override bool Checked => isChecked;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(Command.CanExecute(Parameter));

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Command.CanExecute(Parameter)) return Task.CompletedTask;

        if (Command is IAsyncRelayCommand asyncCommand)
            return asyncCommand.ExecuteAsync(Parameter);

        Command.Execute(Parameter);
        return Task.CompletedTask;
    }
}
