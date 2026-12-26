using CommunityToolkit.Mvvm.ComponentModel;

namespace SkyCD.Presentation.ViewModels;

public sealed partial class OptionsSidebarEntry(
    string title, OptionsSettingCategory? category, OptionsSidebarEntry? parent = null) : ObservableObject
{
    [ObservableProperty] private bool isExpanded = true;

    public string Title { get; } = title;
    public OptionsSettingCategory? Category { get; } = category;
    public OptionsSidebarEntry? Parent { get; } = parent;
    public int Depth => Parent is null ? 0 : 1;
    public bool IsGroupHeader => Category is null;
    public bool IsChild => Parent is not null;
}
