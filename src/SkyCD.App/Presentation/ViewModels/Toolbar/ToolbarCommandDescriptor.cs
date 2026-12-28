using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SkyCD.Presentation.ViewModels;

/// <summary>
/// One command the toolbar can host: a stable id, the localized category and label to show in the
/// customization dialog, optional encoded icon artwork, and the live command instance the toolbar invokes.
/// </summary>
public sealed class ToolbarCommandDescriptor : ObservableObject
{
    private bool isChecked;
    private bool isVisible = true;

    public required string Id { get; init; }

    public required string Category { get; init; }

    public required string Label { get; init; }
    public string? Description { get; init; }

    /// <summary>Encoded toolbar artwork, or null for a text-only button.</summary>
    public byte[]? Icon { get; init; }

    public required ICommand Command { get; init; }

    public bool IsVisible
    {
        get => isVisible;
        internal set => SetProperty(ref isVisible, value);
    }

    public object? CommandParameter { get; init; }

    /// <summary>
    /// Whether the command is a checkable view toggle. Non-toggle commands never report a checked state
    /// and keep invoke-only automation semantics.
    /// </summary>
    public bool IsToggle { get; init; }

    /// <summary>
    /// The current checked state of a toggle command, derived from the same view-model state the View menu
    /// uses, so the toolbar and the menu never disagree.
    /// </summary>
    public bool IsChecked
    {
        get => isChecked;
        set => SetProperty(ref isChecked, value);
    }
}
