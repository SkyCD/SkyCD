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

internal sealed class FindMenuAction(ILocalizationService localizer, MainWindowViewModel window)
    : BuiltInMenuItem("skycd.find", TextKeys.Find, localizer)
{
    public override string? Description => Localizer.Get("core.menu.commands.find");
    public override string? Key => "edit_find";
    public override string? InputGesture => "Ctrl+F";
    public override object? DisplayIcon => window.IsQuickFilterOpen ? '✓' : '\u00A0';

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
        window.IsQuickFilterOpen = true;
        Requested?.Invoke(window, EventArgs.Empty);
    }
}
