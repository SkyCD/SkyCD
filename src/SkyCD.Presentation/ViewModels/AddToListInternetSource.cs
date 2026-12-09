using Avalonia.Media;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Presentation.ViewModels;

public sealed record AddToListInternetSource(
    string DisplayName,
    string? Protocol = null,
    AccountConnectorItemViewModel? Connector = null,
    IImage? SourceIcon = null,
    ILiveSource? LiveSource = null,
    string? FolderType = null);
