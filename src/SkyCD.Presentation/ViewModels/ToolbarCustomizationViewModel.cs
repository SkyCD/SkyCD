using SkyCD.Presentation.Localization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

/// <summary>
/// Edits a working copy of the toolbar layout for the Options window; the page is only handed to
/// <see cref="MainWindowViewModel.ApplyToolbarLayout"/> when Save accepts it.
/// </summary>
public sealed partial class ToolbarCustomizationViewModel : ObservableObject
{
    private readonly IReadOnlyList<ToolbarItemDocument> originalLayout;
    private readonly Dictionary<string, ToolbarCommandChoiceViewModel> choicesById;
    private readonly IReadOnlyList<ToolbarItemDocument> defaultLayout;

    public ToolbarCustomizationViewModel(
        IReadOnlyList<ToolbarCommandDescriptor> commands,
        IEnumerable<ToolbarItemDocument> layout,
        IReadOnlyList<ToolbarItemDocument>? defaultLayout = null)
    {
        this.defaultLayout = defaultLayout ?? ToolbarLayout.CreateDefault();
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(layout);
        choicesById = new Dictionary<string, ToolbarCommandChoiceViewModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var command in commands)
        {
            var choice = new ToolbarCommandChoiceViewModel(command);
            choicesById[command.Id] = choice;
            AvailableCommands.Add(choice);
        }

        LoadLayout(layout);
        originalLayout = GetLayout();
    }

    public ObservableCollection<ToolbarCommandChoiceViewModel> AvailableCommands { get; } = [];

    public ObservableCollection<ToolbarEntryViewModel> SelectedItems { get; } = [];

    [ObservableProperty] private ToolbarCommandChoiceViewModel? selectedCommand;

    [ObservableProperty] private ToolbarEntryViewModel? selectedItem;

    public IReadOnlyList<ToolbarItemDocument> GetLayout() => SelectedItems.Select(entry => entry.ToDocument()).ToArray();

    public bool HasLayoutChanges() => !GetLayout().Select(item => (item.Kind, item.CommandId))
        .SequenceEqual(originalLayout.Select(item => (item.Kind, item.CommandId)));

    partial void OnSelectedCommandChanged(ToolbarCommandChoiceViewModel? value)
    {
        AddCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedItemChanged(ToolbarEntryViewModel? value)
    {
        NotifyEntryCommands();
    }

    private bool CanAdd() => SelectedCommand is { IsInToolbar: false };

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add()
    {
        if (SelectedCommand is { } choice)
        {
            InsertCommand(choice, InsertionIndex);
        }
    }

    public void InsertCommand(ToolbarCommandChoiceViewModel choice, int index)
    {
        if (choice.IsInToolbar || !AvailableCommands.Contains(choice) || index < 0 || index > SelectedItems.Count)
        {
            return;
        }

        var entry = ToolbarEntryViewModel.FromCommand(choice.Descriptor);
        SelectedItems.Insert(index, entry);
        choice.IsInToolbar = true;
        SelectedItem = entry;
        AddCommand.NotifyCanExecuteChanged();
        AddSeparatorCommand.NotifyCanExecuteChanged();
    }

    private bool CanAddSeparator() => SelectedItems.Count > 0;

    [RelayCommand(CanExecute = nameof(CanAddSeparator))]
    private void AddSeparator()
    {
        var entry = ToolbarEntryViewModel.CreateSeparator();
        SelectedItems.Insert(InsertionIndex, entry);
        SelectedItem = entry;
    }

    private Func<string, string, Task<bool>>? deleteConfirmation;

    /// <summary>
    /// Sets the Yes/No confirmation shown before a toolbar entry is removed. When it is not set the
    /// entry is removed immediately from the staged layout.
    /// </summary>
    public void SetDeleteConfirmation(Func<string, string, Task<bool>>? confirm) =>
        deleteConfirmation = confirm;

    private bool CanRemove(ToolbarEntryViewModel? row) => (row ?? SelectedItem) is not null;

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private async Task RemoveAsync(ToolbarEntryViewModel? row)
    {
        if ((row ?? SelectedItem) is not { } entry)
        {
            return;
        }

        // No ConfigureAwait(false): the removal below touches UI-bound state and must resume on the caller's context.
        if (deleteConfirmation is not null && !await deleteConfirmation(
                LocalizationService.Current.Get(AppUiKeys.Remove),
                LocalizationService.Current.Format(TextKeys.RemoveToolbarEntryConfirm, entry.Label)))
        {
            return;
        }

        RemoveEntry(entry);
    }

    public void RemoveEntry(ToolbarEntryViewModel entry)
    {
        var index = SelectedItems.IndexOf(entry);
        if (index < 0)
        {
            return;
        }

        SelectedItems.RemoveAt(index);
        SelectedItem = SelectedItems.Count == 0 ? null : SelectedItems[Math.Min(index, SelectedItems.Count - 1)];
        RefreshAvailability();
        AddCommand.NotifyCanExecuteChanged();
        AddSeparatorCommand.NotifyCanExecuteChanged();
    }

    private bool CanMoveUp() => SelectedItem is not null && SelectedItems.IndexOf(SelectedItem) > 0;

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => MoveSelectedItem(-1);

    private bool CanMoveDown() =>
        SelectedItem is not null && SelectedItems.IndexOf(SelectedItem) is var index && index >= 0 &&
        index < SelectedItems.Count - 1;

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => MoveSelectedItem(1);

    [RelayCommand]
    private void Reset() => LoadLayout(defaultLayout);

    private void MoveSelectedItem(int offset)
    {
        if (SelectedItem is not { } moved)
        {
            return;
        }

        MoveEntry(moved, SelectedItems.IndexOf(moved) + offset);
    }

    public void MoveEntry(ToolbarEntryViewModel moved, int target)
    {
        var index = SelectedItems.IndexOf(moved);
        if (index < 0 || target < 0 || target >= SelectedItems.Count || index == target)
        {
            return;
        }

        SelectedItems.Move(index, target);
        SelectedItem = moved;
        NotifyEntryCommands();
    }

    private void LoadLayout(IEnumerable<ToolbarItemDocument> layout)
    {
        SelectedItems.Clear();
        foreach (var item in layout)
        {
            if (string.Equals(item.Kind, ToolbarItemDocument.SeparatorKind, StringComparison.OrdinalIgnoreCase))
            {
                SelectedItems.Add(ToolbarEntryViewModel.CreateSeparator());
            }
            else if (item.CommandId is { } id && choicesById.TryGetValue(id, out var choice))
            {
                SelectedItems.Add(ToolbarEntryViewModel.FromCommand(choice.Descriptor));
            }
        }

        SelectedItem = SelectedItems.FirstOrDefault();
        RefreshAvailability();
        AddCommand.NotifyCanExecuteChanged();
        AddSeparatorCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Recomputes which commands are already on the toolbar after any list change.</summary>
    private void RefreshAvailability()
    {
        var present = SelectedItems
            .Select(entry => entry.CommandId)
            .Where(id => id is not null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var choice in AvailableCommands)
        {
            choice.IsInToolbar = present.Contains(choice.Descriptor.Id);
        }

        AddCommand.NotifyCanExecuteChanged();
    }

    private int InsertionIndex
    {
        get
        {
            var index = SelectedItem is null ? -1 : SelectedItems.IndexOf(SelectedItem);
            return index < 0 ? SelectedItems.Count : index + 1;
        }
    }

    private void NotifyEntryCommands()
    {
        RemoveCommand.NotifyCanExecuteChanged();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }
}
