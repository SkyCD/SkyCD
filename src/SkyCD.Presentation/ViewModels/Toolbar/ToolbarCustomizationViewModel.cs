using SkyCD.Presentation.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;
using SkyCD.Documents;
using SkyCD.UI.Controls.Toolbars;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

/// <summary>
/// Edits a working copy of the toolbar layout for the Options window; the page is only handed to
/// <see cref="MainWindowViewModel.ApplyToolbarLayout"/> when Save accepts it.
/// </summary>
public sealed class ToolbarCustomizationViewModel
{
    private readonly IReadOnlyList<ToolbarItemDocument> originalLayout;
    private readonly IReadOnlyList<ToolbarItemDocument> defaultLayout;
    private readonly Dictionary<string, ToolbarConfiguratorItem> availableById;
    private readonly List<ToolbarConfiguratorItem> availableButtons = [];
    private readonly List<ToolbarConfiguratorItem> configuredButtons = [];

    public ToolbarCustomizationViewModel(
        IReadOnlyList<ToolbarCommandDescriptor> commands,
        IEnumerable<ToolbarItemDocument> layout,
        IReadOnlyList<ToolbarItemDocument>? defaultLayout = null,
        Func<string?, IImage?>? iconResolver = null, Func<byte[], IImage?>? pluginIconResolver = null)
    {
        this.defaultLayout = defaultLayout ?? ToolbarLayout.CreateDefault();
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(layout);
        availableById = new Dictionary<string, ToolbarConfiguratorItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var command in commands)
        {
            var item = new ToolbarConfiguratorItem
            {
                Id = command.Id,
                Label = MnemonicText.Strip(command.Label),
                Category = command.Category,
                Icon = command.Icon is { Length: > 0 } artwork
                    ? pluginIconResolver?.Invoke(artwork) : iconResolver?.Invoke(command.IconPath)
            };
            availableById[command.Id] = item;
            availableButtons.Add(item);
        }

        LoadLayout(layout);
        originalLayout = GetLayout();
    }

    public IReadOnlyList<ToolbarConfiguratorItem> AvailableButtons => availableButtons;

    public IReadOnlyList<ToolbarConfiguratorItem> ConfiguredButtons => configuredButtons;

    public IReadOnlyList<ToolbarItemDocument> GetLayout() => configuredButtons
        .Select(item => item.IsSeparator
            ? ToolbarItemDocument.Separator()
            : ToolbarItemDocument.Command(item.Id!))
        .ToArray();

    public bool HasLayoutChanges() => !GetLayout().Select(item => (item.Kind, item.CommandId))
        .SequenceEqual(originalLayout.Select(item => (item.Kind, item.CommandId)));

    public void ReplaceConfiguredButtons(IEnumerable<ToolbarConfiguratorItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        configuredButtons.Clear();
        configuredButtons.AddRange(items);
    }

    public void Reset() => LoadLayout(defaultLayout);

    private void LoadLayout(IEnumerable<ToolbarItemDocument> layout)
    {
        configuredButtons.Clear();
        foreach (var item in layout)
        {
            if (string.Equals(item.Kind, ToolbarItemDocument.SeparatorKind, StringComparison.OrdinalIgnoreCase))
            {
                configuredButtons.Add(ToolbarConfiguratorItem.Separator(
                    LocalizationService.Current.Get(AppUiKeys.Separator)));
            }
            else if (item.CommandId is { } id && availableById.TryGetValue(id, out var command))
            {
                configuredButtons.Add(command);
            }
        }
    }
}
