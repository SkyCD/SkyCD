namespace SkyCD.Plugin.Release;

public interface INuGetRegistryClient
{
    Task<string?> GetPackageDigestAsync(string packageId, string version);
}
