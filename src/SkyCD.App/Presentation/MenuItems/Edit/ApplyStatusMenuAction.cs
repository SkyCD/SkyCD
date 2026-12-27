using System;
using System.Linq;
using SkyCD.Core.Catalog.Writing;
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
    : BuiltInMenuItem("skycd.clear-status", TextKeys.Default, localizer), IContextualMenuItem
{
    private Status status = new(null, null, false);

    internal ApplyStatusMenuAction ForStatus(Status target)
    {
        status = target;
        return this;
    }

    internal sealed record Status(string? Name, object? Icon, bool Enabled);

    public override string CommandId => status.Name is null ? base.CommandId : $"skycd.apply-status.{status.Name}";
    public override bool CanExecuteInMenu => Enabled && catalogViewModel.IsDeleteEnabled;
    public override string? Description => status.Name is null
        ? Localizer.Get("core.menu.commands.clear_status")
        : Localizer.Format("core.menu.commands.apply_status", status.Name);
    public override string Title => status.Name ?? base.Title;
    public override object? Parameter => status.Name;
    public override object? DisplayIcon => status.Icon;
    public override bool Enabled => status.Enabled;

    public override Task<bool> IsEnabledAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection) =>
        Task.FromResult(CanExecuteInMenu);

    public override Task ExecuteAsync(ICatalog catalog, IReadOnlyCollection<CatalogItem> selection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecuteInMenu) return Task.CompletedTask;

        ApplyStatus();
        return Task.CompletedTask;
    }
    internal void ApplyStatus()
    {
        var targets = catalogViewModel.GetSelectedBrowserItems();
        if (targets.Count == 0)
        {
            return;
        }

        var variant = catalogViewModel.FindStatusVariant(status.Name);

        // Record old statuses for undo
        var oldStatuses = targets.ToDictionary(t => t, t => (t.Status, t.UnresolvedAscdStatus));
        var oldProperties = targets.ToDictionary(t => t.Id, t => new PropertiesCollection(t.Properties));
        catalogViewModel.RunCatalogEdit(Localizer.Get(TextKeys.Status), () =>
        {

            if (variant is null)
            {
                foreach (var target in targets)
                {
                    CatalogStatusMetadata.Apply(target, null);
                    target.UnresolvedAscdStatus = null;
                }

                catalogViewModel.ShowTransientStatus(targets.Count == 1
                    ? Localizer.Format(TextKeys.ClearedStatusFor, targets[0].Name)
                    : Localizer.Format(TextKeys.ClearedStatusForItems, targets.Count));
            }
            else
            {
                var applicableTargets = targets
                    .Where(target => MainWindowViewModel.IsStatusApplicableToItem(variant, target))
                    .ToArray();
                foreach (var target in applicableTargets)
                {
                    CatalogStatusMetadata.Apply(target, variant);
                    target.UnresolvedAscdStatus = null;
                }

                if (applicableTargets.Length == 0)
                {
                    catalogViewModel.StatusText = Localizer.Format(TextKeys.StatusIsNotSupportedForSelectedItemTypes, variant.Name);
                }
                else
                {
                    catalogViewModel.ShowTransientStatus(applicableTargets.Length == 1
                        ? Localizer.Format(TextKeys.StatusAppliedTo, variant.Name, applicableTargets[0].Name)
                        : Localizer.Format(TextKeys.StatusAppliedToItems, variant.Name, applicableTargets.Length));
                }

                // Record status changes for undo
                foreach (var target in applicableTargets)
                {
                    if (oldStatuses.TryGetValue(target, out var oldStatus))
                    {
                        catalogViewModel.UndoManager?.RecordStatusChange(target, oldStatus.Status, variant.Name, oldStatus.UnresolvedAscdStatus);
                    }
                }
            }

            // Record status clears for undo
            if (variant is null)
            {
                foreach (var target in targets)
                {
                    if (oldStatuses.TryGetValue(target, out var oldStatus))
                    {
                        catalogViewModel.UndoManager?.RecordStatusChange(target, oldStatus.Status, null, oldStatus.UnresolvedAscdStatus);
                    }
                }
            }

            catalogViewModel.PersistStatusChanges(targets, oldProperties);
        });
        catalogViewModel.UpdateUndoRedoState();
        catalogViewModel.MarkCatalogEdited(isUndoRecorded: true);
        catalogViewModel.RefreshBrowserItemsForSelection();
    }
}
