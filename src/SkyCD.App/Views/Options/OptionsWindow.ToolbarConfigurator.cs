using System;
using System.Collections.Specialized;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.App.Views;

public partial class OptionsWindow
{
    private ToolbarCustomizationViewModel? observedToolbarEditor;
    private bool loadingToolbarEditor;

    private void InitializeToolbarConfigurator()
    {
        ToolbarEditor.ConfiguredButtons.CollectionChanged += OnToolbarConfiguredButtonsChanged;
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
