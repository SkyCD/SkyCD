using SkyCD.SDK.Sources.Live;

namespace SkyCD.Presentation.ViewModels;

public sealed record AddToListCaptureSource(string ProviderId, string DisplayName, ILiveSourceCapability LiveSource, string FolderType);
