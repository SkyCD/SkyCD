namespace SkyCD.Plugin.Release;

public sealed record ReleaseInfo(bool Draft, IReadOnlyList<string> AssetNames);
