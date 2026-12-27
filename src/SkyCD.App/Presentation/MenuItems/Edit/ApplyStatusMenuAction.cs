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

internal sealed class ApplyStatusMenuAction(ILocalizationService localizer, MainWindowViewModel window, ApplyStatusMenuAction.Status status)
    : BuiltInMenuItem(status.Name is null ? "skycd.clear-status" : $"skycd.apply-status.{status.Name}", TextKeys.Default, localizer)
{
    internal sealed record Status(string? Name, object? Icon, bool Enabled);

    public override bool CanExecuteInMenu => Enabled && window.IsDeleteEnabled;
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

        Run();
        return Task.CompletedTask;
    }
    internal void Run()
    {
        var targets = window.GetSelectedBrowserItems();
        if (targets.Count == 0)
        {
            return;
        }

        var variant = window.FindStatusVariant(status.Name);

        // Record old statuses for undo
        var oldStatuses = targets.ToDictionary(t => t, t => (t.Status, t.UnresolvedAscdStatus));
        var oldProperties = targets.ToDictionary(t => t.Id, t => new PropertiesCollection(t.Properties));
        window.RunCatalogEdit(Localizer.Get(TextKeys.Status), () =>
        {

            if (variant is null)
            {
                foreach (var target in targets)
                {
                    CatalogStatusMetadata.Apply(target, null);
                    target.UnresolvedAscdStatus = null;
                }

                window.ShowTransientStatus(targets.Count == 1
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
                    window.StatusText = Localizer.Format(TextKeys.StatusIsNotSupportedForSelectedItemTypes, variant.Name);
                }
                else
                {
                    window.ShowTransientStatus(applicableTargets.Length == 1
                        ? Localizer.Format(TextKeys.StatusAppliedTo, variant.Name, applicableTargets[0].Name)
                        : Localizer.Format(TextKeys.StatusAppliedToItems, variant.Name, applicableTargets.Length));
                }

                // Record status changes for undo
                foreach (var target in applicableTargets)
                {
                    if (oldStatuses.TryGetValue(target, out var oldStatus))
                    {
                        window.UndoManager?.RecordStatusChange(target, oldStatus.Status, variant.Name, oldStatus.UnresolvedAscdStatus);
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
                        window.UndoManager?.RecordStatusChange(target, oldStatus.Status, null, oldStatus.UnresolvedAscdStatus);
                    }
                }
            }

            window.PersistStatusChanges(targets, oldProperties);
        });
        window.UpdateUndoRedoState();
        window.MarkCatalogEdited(isUndoRecorded: true);
        window.RefreshBrowserItemsForSelection();
    }
}
