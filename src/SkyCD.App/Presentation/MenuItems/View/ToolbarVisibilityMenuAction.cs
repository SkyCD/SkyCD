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

internal sealed class ToolbarVisibilityMenuAction(ILocalizationService localizer, MainWindowViewModel window, ToolbarVisibilityMenuAction.Toolbar toolbar, bool isChecked)
    : BuiltInMenuItem($"skycd.toolbar-visibility.{toolbar.Id}", string.Empty, localizer)
{
    internal sealed record Toolbar(string Id, string Title);

    public override string Title => toolbar.Title;
    public override string? Description => Localizer.Format("core.menu.commands.toolbar_visibility", toolbar.Title);
    public override MenuItemToggleType ToggleType => MenuItemToggleType.CheckBox;
    public override bool Checked => isChecked;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var visible = !window.IsToolbarVisible(toolbar.Id);
        window.SetToolbarVisibility(toolbar.Id, visible);
        if (visible)
        {
            window.SelectedToolbarId = toolbar.Id;
        }
        else if (StringComparer.OrdinalIgnoreCase.Equals(toolbar.Id, window.SelectedToolbarId))
        {
            window.SelectedToolbarId = window.GetDockedToolbarIds(bottom: false)
                .Concat(window.GetDockedToolbarIds(bottom: true)).FirstOrDefault(window.IsToolbarVisible);
        }

        window.NotifyToolbarVisibilityChanged();
        return Task.CompletedTask;
    }
}
