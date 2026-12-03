namespace SkyCD.Plugin.Release;

public sealed record ReleaseManifest(string PackageId, string Version, string? Tag, string Filename, string Sha256, bool Publish, string Repository);
