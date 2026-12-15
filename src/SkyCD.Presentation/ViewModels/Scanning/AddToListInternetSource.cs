using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Presentation.ViewModels;

public sealed record AddToListInternetSource(string DisplayName, ILiveSource LiveSource, string FolderType, string? Group = null);
