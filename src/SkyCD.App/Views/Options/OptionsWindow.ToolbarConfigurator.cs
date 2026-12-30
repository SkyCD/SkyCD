using System;
using System.Collections.Specialized;
using System.Linq;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Toolbars;

namespace SkyCD.App.Views;

public partial class OptionsWindow
{
    private ToolbarCustomizationViewModel? observedToolbarEditor;
    private bool loadingToolbarEditor;

    private void InitializeToolbarConfigurator()
    {
        ToolbarEditor.ConfiguredButtons.CollectionChanged += OnToolbarConfiguredButtonsChanged;
        ToolbarEditor.DropRequested += OnToolbarDropRequested;
        ToolbarEditor.ResetRequested += OnToolbarResetRequested;
    }

    private void BindToolbarConfigurator()
    {
        LoadToolbarConfigurator((DataContext as OptionsDialogViewModel)?.Toolbar);
    }

    private void LoadToolbarConfigurator(ToolbarCustomizationViewModel? editor)
    {
        loadingToolbarEditor = true;
        try
        {
            observedToolbarEditor = editor;
            ToolbarEditor.AvailableButtons.Clear();
            ToolbarEditor.ConfiguredButtons.Clear();
            if (editor is null)
            {
                return;
            }

            foreach (var item in editor.AvailableButtons)
            {
                ToolbarEditor.AvailableButtons.Add(item);
            }

            foreach (var item in editor.ConfiguredButtons)
            {
                ToolbarEditor.ConfiguredButtons.Add(item);
            }
        }
        finally
        {
            loadingToolbarEditor = false;
        }
    }

    private void OnToolbarConfiguredButtonsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (loadingToolbarEditor || observedToolbarEditor is null)
        {
            return;
        }

        observedToolbarEditor.ReplaceConfiguredButtons(ToolbarEditor.ConfiguredButtons);
    }

    private void OnToolbarDropRequested(object? sender, ToolbarDropRequestedEventArgs e)
    {
        if (loadingToolbarEditor || observedToolbarEditor is null)
        {
            return;
        }

        var buttons = ToolbarEditor.ConfiguredButtons;
        if (e.SourceIndex is { } sourceIndex)
        {
            if (sourceIndex < 0 || sourceIndex >= buttons.Count || !ReferenceEquals(buttons[sourceIndex], e.Item))
            {
                return;
            }

            if (e.TargetIndex is not { } targetIndex)
            {
                buttons.RemoveAt(sourceIndex);
            }
            else if (targetIndex >= 0 && targetIndex < buttons.Count && targetIndex != sourceIndex)
            {
                buttons.Move(sourceIndex, targetIndex);
            }
            else
            {
                return;
            }
        }
        else
        {
            if (e.TargetIndex is not { } insertIndex || insertIndex < 0 || insertIndex > buttons.Count
                || !ToolbarEditor.AvailableButtons.Contains(e.Item)
                || (!e.Item.IsSeparator && buttons.Any(item => !item.IsSeparator
                    && string.Equals(item.Id, e.Item.Id, StringComparison.OrdinalIgnoreCase))))
            {
                return;
            }

            var entry = e.Item.IsSeparator
                ? ToolbarConfiguratorItem.Separator(
                    string.IsNullOrWhiteSpace(e.Item.Label) ? ToolbarEditor.SeparatorText : e.Item.Label)
                : e.Item;
            buttons.Insert(insertIndex, entry);
        }

        e.Accepted = true;
    }

    private void OnToolbarResetRequested(object? sender, EventArgs e)
    {
        if (observedToolbarEditor is not { } editor)
        {
            return;
        }

        editor.Reset();
        LoadToolbarConfigurator(editor);
    }
}
