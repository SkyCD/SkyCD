using CommunityToolkit.Mvvm.ComponentModel;

namespace SkyCD.Presentation.ViewModels;

/// <summary>A single discoverable MCP tool with its exposure toggle.</summary>
public sealed partial class McpToolItemViewModel : ObservableObject
{
    public McpToolItemViewModel(string name, string commandPath, string? description)
    {
        Name = name;
        CommandPath = commandPath;
        Description = string.IsNullOrWhiteSpace(description) ? commandPath : description.Trim();
    }

    public string Name { get; }

    public string CommandPath { get; }
    public string Description { get; }

    [ObservableProperty] private bool isExposed;
}
