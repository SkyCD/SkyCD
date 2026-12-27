using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.File;

internal sealed class SaveCatalogMenuAction(ILocalizationService localizer, MainWindowViewModel window)
    : BuiltInMenuItem("skycd.save-catalog", TextKeys.Save, localizer)
{
    public override bool CanExecuteInMenu => window.IsSaveEnabled;
    public override string? Description => Localizer.Get("core.menu.commands.save_catalog");
    public override string? InputGesture => "Ctrl+S";

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        Run();
        return Task.CompletedTask;
    }
    internal event EventHandler? Requested;

    internal void Run()
    {
        if (Requested is { } request)
        {
            request(window, EventArgs.Empty);
            return;
        }

        if (string.IsNullOrWhiteSpace(window.CurrentCatalogPath))
        {
            window.StatusText = Localizer.Get(TextKeys.UseSaveAsToSelectFileLocation);
            return;
        }

        window.CompleteSaveCatalog(window.CurrentCatalogPath);
    }
}
