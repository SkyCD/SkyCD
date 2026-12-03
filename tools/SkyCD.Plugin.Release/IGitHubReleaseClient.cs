namespace SkyCD.Plugin.Release;

public interface IGitHubReleaseClient
{
    Task<ReleaseInfo?> GetAsync(string tag);
    string Download(string tag, string filename, string directory);
    void Create(string tag, string package);
    void Upload(string tag, string package);
}
