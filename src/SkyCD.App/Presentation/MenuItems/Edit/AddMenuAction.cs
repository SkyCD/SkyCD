using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class AddMenuAction(ILocalizationService localizer, MainWindowViewModel window)
    : BuiltInMenuItem("skycd.add", TextKeys.Add, localizer)
{
    public override string? Description => Localizer.Get("core.menu.commands.add_item");
    public override string? InputGesture => "F2";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Run();
        return Task.CompletedTask;
    }
    internal event EventHandler? Requested;

    internal void Run()
    {
        Requested?.Invoke(window, EventArgs.Empty);
    }
}
