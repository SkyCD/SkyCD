using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Presentation.ViewModels;

public sealed record AddToListCaptureSource(string ProviderId, string DisplayName,
    ISourceFactoryPluginCapability? LegacyProvider = null, ILiveSource? LiveSource = null, string? FolderType = null);
