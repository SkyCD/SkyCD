using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using SkyCD.App.Icons;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Toolbars;

namespace SkyCD.App.Views;

public partial class MainWindow
{
    private const double ToolbarDragThreshold = 4;
    private Point toolbarDragStart;
    private ClassicToolbar? draggedToolbar;
    private IPointer? toolbarDragPointer;

    private void OnToolbarItemsChanged(object? sender, EventArgs e)
    {
        if (sender is MainWindowViewModel viewModel)
        {
            RebuildToolbar(viewModel);
        }
    }

    private void OnToolbarStateChanged(object? sender, EventArgs e)
    {
        if (sender is not MainWindowViewModel viewModel)
        {
            return;
        }

        foreach (var command in viewModel.GetToolbarCommands(MainWindowViewModel.FileToolbarId))
        {
            if (command.IsToggle)
            {
                MainToolbar.SetCheckedState(command.Id, command.IsChecked);
            }
        }
    }

    private void OnToolbarLayoutChanged(object? sender, EventArgs e)
    {
        if (sender is not MainWindowViewModel viewModel)
        {
            return;
        }

        var options = LoadAppOptions();
        viewModel.SaveToolbarSettings(options);
        SaveAppOptions(options);
    }

    private void RebuildToolbar(MainWindowViewModel viewModel)
    {
        EndToolbarDrag();
        MainToolbar.DragHandle.PointerPressed -= OnToolbarGripPressed;
        MainToolbar.DragHandle.PointerMoved -= OnToolbarGripMoved;
        MainToolbar.DragHandle.PointerReleased -= OnToolbarGripReleased;
        MainToolbar.DragHandle.PointerCaptureLost -= OnToolbarGripCaptureLost;
        TopToolbarDock.Children.Clear();
        BottomToolbarDock.Children.Clear();
        PopulateToolbarDock(TopToolbarDock, viewModel, bottom: false);
        PopulateToolbarDock(BottomToolbarDock, viewModel, bottom: true);
    }

    private void PopulateToolbarDock(WrapPanel dock, MainWindowViewModel viewModel, bool bottom)
    {
        foreach (var id in viewModel.GetDockedToolbarIds(bottom).Where(viewModel.IsToolbarVisible))
        {
            var toolbar = StringComparer.OrdinalIgnoreCase.Equals(id, MainWindowViewModel.FileToolbarId)
                ? MainToolbar
                : new ClassicToolbar();
            toolbar.Tag = id;
            toolbar.DragHandle.PointerPressed += OnToolbarGripPressed;
            toolbar.DragHandle.PointerMoved += OnToolbarGripMoved;
            toolbar.DragHandle.PointerReleased += OnToolbarGripReleased;
            toolbar.DragHandle.PointerCaptureLost += OnToolbarGripCaptureLost;
            dock.Children.Add(toolbar);
            PopulateToolbar(toolbar, viewModel, id);
        }
    }

    private void OnToolbarGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (toolbarDragPointer is null && sender is Control grip
            && grip.FindAncestorOfType<ClassicToolbar>() is { } toolbar
            && e.GetCurrentPoint(grip).Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed)
        {
            toolbarDragStart = e.GetPosition(this);
            draggedToolbar = toolbar;
            toolbarDragPointer = e.Pointer;
            e.Pointer.Capture(grip);
            e.Handled = true;
        }
    }

    private void OnToolbarGripMoved(object? sender, PointerEventArgs e)
    {
        if (draggedToolbar is not { Parent: WrapPanel dock } toolbar
            || e.Pointer != toolbarDragPointer || e.Pointer.Captured != sender)
        {
            return;
        }

        var offset = e.GetPosition(this) - toolbarDragStart;
        if (toolbar.RenderTransform is null && !HasToolbarDragOffset(offset))
        {
            return;
        }

        dock.ZIndex = 1;
        toolbar.ZIndex = 1;
        toolbar.RenderTransform = new TranslateTransform(offset.X, offset.Y);
        e.Handled = true;
    }

    private static bool HasToolbarDragOffset(Point offset) =>
        Math.Abs(offset.X) >= ToolbarDragThreshold || Math.Abs(offset.Y) >= ToolbarDragThreshold;

    private void OnToolbarGripCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (e.Pointer == toolbarDragPointer)
        {
            EndToolbarDrag();
        }
    }

    private void EndToolbarDrag()
    {
        var pointer = toolbarDragPointer;
        toolbarDragPointer = null;
        if (draggedToolbar is { } toolbar)
        {
            toolbar.ClearValue(RenderTransformProperty);
            toolbar.ClearValue(ZIndexProperty);
            if (toolbar.Parent is WrapPanel dock)
            {
                dock.ClearValue(ZIndexProperty);
            }

            draggedToolbar = null;
            if (pointer?.Captured == toolbar.DragHandle)
            {
                pointer.Capture(null);
            }
        }
    }

    private void OnToolbarGripReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer != toolbarDragPointer || e.Pointer.Captured != sender
            || e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased)
        {
            return;
        }

        var toolbarId = draggedToolbar?.Tag as string;
        var positionInWindow = e.GetPosition(this);
        var moved = HasToolbarDragOffset(positionInWindow - toolbarDragStart);
        EndToolbarDrag();
        e.Handled = true;
        if (!moved || toolbarId is not { } id || DataContext is not MainWindowViewModel viewModel
            || !new Rect(Bounds.Size).Contains(positionInWindow))
        {
            return;
        }

        var bottom = e.GetPosition(MainLayoutGrid).Y >= MainLayoutGrid.Bounds.Height / 2;
        var dock = bottom ? BottomToolbarDock : TopToolbarDock;
        var position = e.GetPosition(dock);
        var next = dock.Children.OfType<ClassicToolbar>().FirstOrDefault(toolbar =>
            toolbar.Tag is string otherId && !StringComparer.OrdinalIgnoreCase.Equals(otherId, id)
            && (position.Y < toolbar.Bounds.Top
                || (position.Y < toolbar.Bounds.Bottom && position.X < toolbar.Bounds.Center.X)));
        viewModel.MoveToolbar(id, bottom, next?.Tag as string);
    }

    private void PopulateToolbar(ClassicToolbar toolbar, MainWindowViewModel viewModel, string id)
    {
        var commands = viewModel.GetToolbarCommands(id, trackSelection: true)
            .ToDictionary(command => command.Id, StringComparer.OrdinalIgnoreCase);
        toolbar.Items.Clear();
        foreach (var entry in viewModel.GetToolbarEntries(id))
        {
            if (string.Equals(entry.Kind, ToolbarItemDocument.SeparatorKind, StringComparison.OrdinalIgnoreCase))
            {
                toolbar.Items.Add(new ClassicToolbarSeparator());
                continue;
            }

            if (entry.CommandId is not { } commandId || !commands.TryGetValue(commandId, out var descriptor))
            {
                continue;
            }

            toolbar.Items.Add(new ClassicToolbarButton
            {
                CommandId = descriptor.Id,
                Command = descriptor.Command,
                CommandParameter = descriptor.CommandParameter,
                Text = descriptor.Label,
                ImageSrc = LoadToolbarIcon(descriptor.IconPath),
                IsToggle = descriptor.IsToggle,
                IsChecked = descriptor.IsChecked
            });
        }
    }

    private IImage? LoadToolbarIcon(string? iconPath)
    {
        if (string.IsNullOrEmpty(iconPath))
        {
            return null;
        }

        if (toolbarIcons.TryGetValue(iconPath, out var cached))
        {
            return cached;
        }

        // Keys of the project-owned glyph dictionary render as vector images; asset paths fall back to bitmaps.
        var icon = ToolbarIconResolver.Resolve(iconPath)
            ?? throw new InvalidOperationException($"Toolbar command icon '{iconPath}' could not be resolved.");
        toolbarIcons[iconPath] = icon;
        return icon;
    }
}
