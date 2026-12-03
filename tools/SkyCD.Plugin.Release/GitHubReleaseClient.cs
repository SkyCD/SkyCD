using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace SkyCD.Plugin.Release;

public sealed class GitHubReleaseClient(ReleaseOptions options, ICommandRunner commands, HttpClient http) : IGitHubReleaseClient
{
    public async Task<ReleaseInfo?> GetAsync(string tag)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{options.Repository}/releases/tags/{Uri.EscapeDataString(tag)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Get("GH_TOKEN"));
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.UserAgent.ParseAdd("SkyCD-Plugin-Release/1.0");
        using var response = await http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStreamAsync());
        return new ReleaseInfo(document.RootElement.GetProperty("draft").GetBoolean(),
            document.RootElement.GetProperty("assets").EnumerateArray().Select(asset => asset.GetProperty("name").GetString()!).ToArray());
    }

    public string Download(string tag, string filename, string directory)
    {
        commands.Run("gh", options.RootDirectory, false, "release", "download", tag, "--repo", options.Repository, "--pattern", filename, "--dir", directory);
        return Path.Combine(directory, filename);
    }

    public void Create(string tag, string package) => commands.Run("gh", options.RootDirectory, false,
        "release", "create", tag, package, "--repo", options.Repository, "--verify-tag", "--title", tag, "--generate-notes");

    // Intentionally omit --clobber: published assets cannot be replaced.
    public void Upload(string tag, string package) => commands.Run("gh", options.RootDirectory, false,
        "release", "upload", tag, package, "--repo", options.Repository);
}
