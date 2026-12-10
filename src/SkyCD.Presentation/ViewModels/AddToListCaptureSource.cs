using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Presentation.ViewModels;

public sealed record AddToListCaptureSource(string ProviderId, string DisplayName, ILiveSource LiveSource, string FolderType);
