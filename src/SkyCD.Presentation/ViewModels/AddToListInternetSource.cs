using Avalonia.Media;

namespace SkyCD.Presentation.ViewModels;

public sealed record AddToListInternetSource(
    string DisplayName,
    string? Protocol = null,
    AccountConnectorItemViewModel? Connector = null,
    IImage? SourceIcon = null);
