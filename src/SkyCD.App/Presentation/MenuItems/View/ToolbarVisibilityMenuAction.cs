using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using Avalonia.Controls;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.View;

internal sealed class ToolbarVisibilityMenuAction(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.toolbar-visibility", string.Empty, "View.Toolbars", localizer), IContextualMenuItem
{
    private bool isChecked;
    private Toolbar? toolbar;

    public override bool CanExecuteInMenu => toolbar is not null;
    public override bool Checked => isChecked;
    public override string CommandId => toolbar is { } target ? $"skycd.toolbar-visibility.{target.Id}" : base.CommandId;
    public override string? Description => Localizer.Format("core.menu.commands.toolbar_visibility", Title);
    public override string Title => toolbar?.Title ?? string.Empty;
    public override MenuItemToggleType ToggleType => MenuItemToggleType.CheckBox;

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (toolbar is not { } target)
        {
            return Task.CompletedTask;
        }

        var visible = !catalogViewModel.IsToolbarVisible(target.Id);
        catalogViewModel.SetToolbarVisibility(target.Id, visible);
        if (visible)
        {
            catalogViewModel.SelectedToolbarId = target.Id;
        }
        else if (StringComparer.OrdinalIgnoreCase.Equals(target.Id, catalogViewModel.SelectedToolbarId))
        {
            catalogViewModel.SelectedToolbarId = catalogViewModel.GetDockedToolbarIds(bottom: false)
                .Concat(catalogViewModel.GetDockedToolbarIds(bottom: true)).FirstOrDefault(catalogViewModel.IsToolbarVisible);
        }

        catalogViewModel.NotifyToolbarVisibilityChanged();
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal ToolbarVisibilityMenuAction ForToolbar(Toolbar target, bool visible)
    {
        toolbar = target;
        isChecked = visible;
        return this;
    }

    internal sealed record Toolbar(string Id, string Title);
}
