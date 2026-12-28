using System.Linq;
using SkyCD.Core.Catalog.Writing;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.MenuItems.Edit;

internal sealed class ApplyStatusMenuAction(ILocalizationService localizer, MainWindowViewModel catalogViewModel)
    : BuiltInMenuItem("skycd.clear-status", TextKeys.Default, "Edit.Status", localizer), IContextualMenuItem
{
    private Status status = new(null, null, false);

    public override bool CanExecuteInMenu => Enabled && catalogViewModel.IsDeleteEnabled;
    public override string CommandId => status.Name is null ? base.CommandId : $"skycd.apply-status.{status.Name}";
    public override string? Description => status.Name is null
        ? Localizer.Get("core.menu.commands.clear_status")
        : Localizer.Format("core.menu.commands.apply_status", status.Name);
    public override object? DisplayIcon => status.Icon;
    public override bool Enabled => status.Enabled;
    public override object? Parameter => status.Name;
    public override string Title => status.Name ?? base.Title;

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        ApplyStatus();
        return Task.CompletedTask;
    }

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    internal void ApplyStatus()
    {
        var selectedItems = catalogViewModel.GetSelectedBrowserItems();
        if (selectedItems.Count == 0)
        {
            return;
        }

        var variant = catalogViewModel.FindStatusVariant(status.Name);
        var originalProperties = selectedItems.ToDictionary(item => item.Id, item => new PropertiesCollection(item.Properties));
        catalogViewModel.RunCatalogEdit(Localizer.Get(TextKeys.Status), () =>
        {
            UpdateStatuses(selectedItems, variant);
            catalogViewModel.PersistStatusChanges(selectedItems, originalProperties);
        });

        catalogViewModel.UpdateUndoRedoState();
        catalogViewModel.MarkCatalogEdited(isUndoRecorded: true);
        catalogViewModel.RefreshBrowserItemsForSelection();
    }

    internal ApplyStatusMenuAction ForStatus(Status target)
    {
        status = target;
        return this;
    }

    private void RecordStatusUndo(
        IReadOnlyDictionary<CatalogDocument, (string? Status, string? UnresolvedAscdStatus)> originalStatuses,
        string? statusName)
    {
        foreach (var (item, previous) in originalStatuses)
        {
            catalogViewModel.UndoManager?.RecordStatusChange(item, previous.Status, statusName, previous.UnresolvedAscdStatus);
        }
    }

    private void ShowStatusResult(IReadOnlyList<CatalogDocument> affectedItems, StatusVariantDocument? variant)
    {
        if (variant is null)
        {
            catalogViewModel.ShowTransientStatus(affectedItems.Count == 1
                ? Localizer.Format(TextKeys.ClearedStatusFor, affectedItems[0].Name)
                : Localizer.Format(TextKeys.ClearedStatusForItems, affectedItems.Count));
        }
        else if (affectedItems.Count == 0)
        {
            catalogViewModel.StatusText = Localizer.Format(TextKeys.StatusIsNotSupportedForSelectedItemTypes, variant.Name);
        }
        else
        {
            catalogViewModel.ShowTransientStatus(affectedItems.Count == 1
                ? Localizer.Format(TextKeys.StatusAppliedTo, variant.Name, affectedItems[0].Name)
                : Localizer.Format(TextKeys.StatusAppliedToItems, variant.Name, affectedItems.Count));
        }
    }

    private void UpdateStatuses(IReadOnlyList<CatalogDocument> selectedItems, StatusVariantDocument? variant)
    {
        var affectedItems = variant is null
            ? selectedItems
            : selectedItems.Where(item => MainWindowViewModel.IsStatusApplicableToItem(variant, item)).ToArray();
        var originalStatuses = affectedItems.ToDictionary(item => item, item => (item.Status, item.UnresolvedAscdStatus));

        foreach (var item in affectedItems)
        {
            CatalogStatusMetadata.Apply(item, variant);
            item.UnresolvedAscdStatus = null;
        }

        ShowStatusResult(affectedItems, variant);
        RecordStatusUndo(originalStatuses, variant?.Name);
    }

    internal sealed record Status(string? Name, object? Icon, bool Enabled);
}
