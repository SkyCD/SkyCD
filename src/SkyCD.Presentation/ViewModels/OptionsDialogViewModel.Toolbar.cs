using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using SkyCD.Documents;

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

    public void SetToolbarCustomization(IReadOnlyList<ToolbarCustomizationTarget> targets, string selectedId)
    {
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
