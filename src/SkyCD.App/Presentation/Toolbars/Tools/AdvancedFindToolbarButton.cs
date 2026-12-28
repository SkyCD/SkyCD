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
using SkyCD.SDK.UI.Toolbars;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.Toolbars.Tools;

[ToolbarCategory(AppUiKeys.ToolsMenu)]
internal sealed class AdvancedFindToolbarButton(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : IToolbarButton
{
    private const string ModalId = "skycd.advanced-search";

    private ModalExtensionManager? modalExtensions;

    public string CommandId => ToolbarCommandIds.AdvancedFind;
    public string? Description => localizer.Get("core.menu.commands.advanced_find");
    public byte[] Icon => BuiltInToolbarArtwork.AdvancedFind;
    public string Title => localizer.Get(TextKeys.AdvancedFind);

    public async Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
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
            catalogViewModel.StatusText = localizer.Format(TextKeys.AdvancedFindFailed, result.Error ?? string.Empty);
        }
    }

    public Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(modalExtensions is not null);

    internal void UpdateModalServices(ModalExtensionManager manager) =>
        modalExtensions = manager.GetModalRegistrations().Any(modal => modal.ModalId == ModalId) ? manager : null;
}
