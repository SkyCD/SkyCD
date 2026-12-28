using System;
using System.Linq;
using Avalonia;
using Avalonia.Data;
using SkyCD.App.Icons;
using SkyCD.Documents;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Toolbars;

namespace SkyCD.App.Views;

public partial class MainWindow
{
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
        MainToolbar.DockDropped -= OnToolbarDropped;
        TopToolbarDock.Children.Clear();
        BottomToolbarDock.Children.Clear();
        PopulateToolbarDock(TopToolbarDock, viewModel, bottom: false);
        PopulateToolbarDock(BottomToolbarDock, viewModel, bottom: true);
        UpdateBottomToolbarDivider();
    }

    private void UpdateBottomToolbarDivider() =>
        BottomToolbarDivider.BorderThickness = BottomToolbarDock.Children.Count > 0
            ? new Thickness(0, 1, 0, 0)
            : default;

    private void PopulateToolbarDock(ToolbarDockPanel dock, MainWindowViewModel viewModel, bool bottom)
    {
        foreach (var id in viewModel.GetDockedToolbarIds(bottom).Where(viewModel.IsToolbarVisible))
        {
            var toolbar = StringComparer.OrdinalIgnoreCase.Equals(id, MainWindowViewModel.FileToolbarId)
                ? MainToolbar
                : new ClassicToolbar();
            toolbar.Tag = id;
            var position = viewModel.GetToolbarPosition(id);
            toolbar.DockRow = position?.Row ?? 0;
            toolbar.DockOffset = position?.Offset ?? 0;
            toolbar.TopDock = TopToolbarDock;
            toolbar.BottomDock = BottomToolbarDock;
            toolbar.DockDropped += OnToolbarDropped;
            dock.Children.Add(toolbar);
            PopulateToolbar(toolbar, viewModel, id);
        }
    }

    private void OnToolbarDropped(ClassicToolbar toolbar, ToolbarDockPanel dock, ClassicToolbar? before)
    {
        if (toolbar.Tag is string id && DataContext is MainWindowViewModel viewModel)
        {
            viewModel.MoveToolbar(id, dock == BottomToolbarDock, before?.Tag as string, toolbar.DockRow, toolbar.DockOffset);
        }

        UpdateBottomToolbarDivider();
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

            var button = new ClassicToolbarButton
            {
                CommandId = descriptor.Id,
                Command = descriptor.Command,
                CommandParameter = descriptor.CommandParameter,
                Text = descriptor.Label,
                Description = descriptor.Description,
                ImageSrc = IconArtworkResolver.TryResolveImage(descriptor.Icon),
                IsToggle = descriptor.IsToggle,
                IsChecked = descriptor.IsChecked
            };
            button.Bind(IsVisibleProperty, new Binding(nameof(ToolbarCommandDescriptor.IsVisible)) { Source = descriptor });
            if (descriptor.IsToggle && !ReferenceEquals(toolbar, MainToolbar))
            {
                button.Bind(ClassicToolbarButton.IsCheckedProperty,
                    new Binding(nameof(ToolbarCommandDescriptor.IsChecked)) { Source = descriptor });
            }

            button.PropertyChanged += (_, args) =>
            {
                if (args.Property == IsVisibleProperty)
                {
                    UpdateToolbarSeparators(toolbar);
                }
            };
            toolbar.Items.Add(button);
        }

        UpdateToolbarSeparators(toolbar);
    }

    private static void UpdateToolbarSeparators(ClassicToolbar toolbar)
    {
        ClassicToolbarSeparator? pending = null;
        var hasVisibleButton = false;
        foreach (var item in toolbar.Items)
        {
            if (item is ClassicToolbarSeparator separator)
            {
                separator.IsVisible = false;
                if (hasVisibleButton)
                {
                    pending ??= separator;
                }
            }
            else if (item is ClassicToolbarButton { IsVisible: true })
            {
                if (pending is not null)
                {
                    pending.IsVisible = true;
                    pending = null;
                }

                hasVisibleButton = true;
            }
        }
    }
}
