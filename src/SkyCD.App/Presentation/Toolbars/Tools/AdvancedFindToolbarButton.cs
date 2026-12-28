using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Host.Modal;
using SkyCD.Presentation.Icons;
using SkyCD.Presentation.Localization;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.UI.Modal;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.Tools;

internal sealed class AdvancedFindToolbarButton(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInToolbarButton(ToolbarCommandIds.AdvancedFind, AppUiKeys.ToolsMenu, TextKeys.AdvancedFind,
        BuiltInToolbarArtwork.AdvancedFind, localizer)
{
    private const string ModalId = "skycd.advanced-search";

    private ModalExtensionManager? modalExtensions;

    public override string? Description => Localizer.Get("core.menu.commands.advanced_find");
    internal override bool CanExecute => modalExtensions is not null;

    public override async Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (modalExtensions is not { } manager)
        {
            return;
        }

        var result = await manager.OpenAsync(new ModalOpenRequest { ModalId = ModalId },
            Timeout.InfiniteTimeSpan, cancellationToken);
        if (!result.Success && !result.Canceled)
        {
            catalogViewModel.StatusText = Localizer.Format(TextKeys.AdvancedFindFailed, result.Error ?? string.Empty);
        }
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecute);

    internal void UpdateModalServices(ModalExtensionManager manager) =>
        modalExtensions = manager.GetModalRegistrations().Any(modal => modal.ModalId == ModalId) ? manager : null;
}
