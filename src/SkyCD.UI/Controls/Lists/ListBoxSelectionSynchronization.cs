using System.Collections;
using System.Linq;
using Avalonia.Controls;

namespace SkyCD.UI.Controls.Lists;

/// <summary>
/// Selection synchronization shared by the browse-list hosts: applies a single/multiple selection
/// to a multiple-selection <see cref="ListBox"/> and reads its selection back.
/// </summary>
internal static class ListBoxSelectionSynchronization
{
    /// <summary>
    /// Reads the control selection into the single and multiple selection values a host exposes.
    /// </summary>
    public static (object? SelectedItem, IList? SelectedItems) Read(ListBox listBox) =>
        (listBox.SelectedItem, listBox.SelectedItems?.Cast<object>().ToList());

    /// <summary>
    /// Applies <paramref name="selectedItem"/> and <paramref name="selectedItems"/> to
    /// <paramref name="listBox"/>, leaving the control untouched when it already matches.
    /// </summary>
    public static void Apply(ListBox listBox, object? selectedItem, IList? selectedItems)
    {
        if (selectedItems is { Count: > 0 } && listBox.Selection is not null)
        {
            var currentSelection = listBox.SelectedItems?.Cast<object>().ToHashSet();
            var newSelection = selectedItems.Cast<object>().Where(static x => x != null).ToHashSet();
            if (currentSelection != null && currentSelection.SetEquals(newSelection))
            {
                return;
            }

            listBox.Selection.Clear();
            var items = listBox.ItemsSource?.Cast<object>().ToList();
            if (items is not null)
            {
                foreach (var selection in selectedItems)
                {
                    if (selection is null)
                    {
                        continue;
                    }

                    var index = items.IndexOf(selection);
                    if (index >= 0)
                    {
                        listBox.Selection.Select(index);
                    }
                }
            }
        }
        else if (selectedItems is { Count: 0 })
        {
            listBox.Selection?.Clear();
            listBox.SelectedItem = null;
        }
        else
        {
            if (!Equals(listBox.SelectedItem, selectedItem))
            {
                listBox.SelectedItem = selectedItem;
            }
        }
    }
}
