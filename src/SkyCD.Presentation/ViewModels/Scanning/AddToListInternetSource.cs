using SkyCD.SDK.Sources.Live;

namespace SkyCD.Presentation.ViewModels;

public sealed record AddToListInternetSource(string DisplayName, ILiveSourceCapability LiveSource, string FolderType, string? Group = null);
