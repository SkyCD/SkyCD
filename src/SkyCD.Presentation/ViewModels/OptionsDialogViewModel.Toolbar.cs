using SkyCD.Presentation.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using SkyCD.Documents;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class OptionsDialogViewModel
{
    private const string ToolbarCategoryId = "toolbar";
    private const int ToolbarCategoryIndex = 9;

    public IReadOnlyList<ToolbarCustomizationTarget> ToolbarTargets { get; private set; } = [];
    public bool ShowToolbarSelector => ToolbarTargets.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Toolbar))]
    private ToolbarCustomizationTarget? selectedToolbarTarget;

    public ToolbarCustomizationViewModel? Toolbar => SelectedToolbarTarget?.Editor;
    public bool IsToolbarCategorySelected => SelectedBuiltInIndex == ToolbarCategoryIndex;
    public bool ShowToolbarSection => IsToolbarCategorySelected && IsCurrentCategoryVisibleInSearch;

    public event EventHandler<ToolbarLayoutAppliedEventArgs>? ToolbarLayoutApplied;

    private Func<string, string, Task<bool>>? deleteConfirmation;

    /// <summary>
    /// Sets the Yes/No confirmation shown before a staged row is removed. The callback receives the
    /// dialog title and the question naming the row; when it is not set removals apply immediately to
    /// the staged list. Saving still applies every staged edit and Cancel still discards them.
    /// </summary>
    public void SetDeleteConfirmation(Func<string, string, Task<bool>>? confirm)
    {
        deleteConfirmation = confirm;
        foreach (var target in ToolbarTargets)
        {
            target.Editor.SetDeleteConfirmation(confirm);
        }
    }

    /// <summary>
    /// Asks the shared Yes/No remove confirmation. Callers must await the result without
    /// ConfigureAwait(false): the removal below touches UI-bound state and must resume on the caller's context.
    /// </summary>
    private Task<bool> ConfirmRemoveAsync(string question) =>
        deleteConfirmation is null
            ? Task.FromResult(true)
            : deleteConfirmation(LocalizationService.Current.Get(AppUiKeys.Remove), question);

    public void SetToolbarCustomization(IReadOnlyList<ToolbarCustomizationTarget> targets, string selectedId)
    {
        foreach (var target in targets)
        {
            target.Editor.SetDeleteConfirmation(deleteConfirmation);
        }

        ToolbarTargets = targets;
        OnPropertyChanged(nameof(ToolbarTargets));
        SelectedToolbarTarget = targets.FirstOrDefault(target => StringComparer.OrdinalIgnoreCase.Equals(target.Id, selectedId))
            ?? targets.FirstOrDefault();
        OnPropertyChanged(nameof(ShowToolbarSelector));
    }

    private IReadOnlyDictionary<string, IReadOnlyList<ToolbarItemDocument>> GetChangedToolbarLayouts() =>
        ToolbarTargets.Where(target => target.Editor.HasLayoutChanges())
            .ToDictionary(target => target.Id, target => target.Editor.GetLayout(), StringComparer.OrdinalIgnoreCase);
}
