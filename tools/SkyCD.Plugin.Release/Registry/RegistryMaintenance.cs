using System.Text.Json;
using System.Text.RegularExpressions;

namespace SkyCD.Plugin.Release;

public sealed class RegistryMaintenance(ReleaseOptions options, ICommandRunner commands, IGitHubReleaseClient github, INuGetRegistryClient registry)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private string Run(string executable, bool capture, params string[] arguments) => commands.Run(executable, options.RootDirectory, capture, arguments);
    private string PackageEndpoint => $"orgs/SkyCD/packages/nuget/{Uri.EscapeDataString(options.PackageId)}";

    public static RegistryReplacement[] Parse(string input)
    {
        var replacements = JsonSerializer.Deserialize<RegistryReplacement[]>(input, JsonOptions)
            ?? throw new InvalidDataException("Registry replacements are required.");
        if (replacements.Length == 0 || replacements.Any(replacement => replacement is null ||
            replacement.OldVersion is not { Length: > 0 } oldVersion || !ReleaseOptions.IsVersion(oldVersion) ||
            replacement.NewVersion is not { Length: > 0 } newVersion || !ReleaseOptions.IsVersion(newVersion) ||
            replacement.Tag is not { Length: > 0 } tag || !Regex.IsMatch(tag, @"\Av[0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z") ||
            !(tag == "v" + newVersion || newVersion.StartsWith(tag[1..] + ".", StringComparison.Ordinal))))
            throw new InvalidDataException("Registry replacements must specify valid old and new NuGet versions and the replacement release tag.");
        var oldVersions = replacements.Select(replacement => replacement.OldVersion).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var newVersions = replacements.Select(replacement => replacement.NewVersion).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (oldVersions.Count != replacements.Length || newVersions.Count != replacements.Length || oldVersions.Overlaps(newVersions))
            throw new InvalidDataException("Registry replacement versions must be unique and disjoint.");
        return replacements;
    }

    public async Task ExecuteAsync(string operation, string input)
    {
        if (options.Get("GITHUB_EVENT_NAME") != "workflow_dispatch" || options.Get("GITHUB_REF_NAME") != "main" ||
            options.Repository != "SkyCD/" + options.PackageId || !options.PackageId.StartsWith("SkyCD.Plugin.", StringComparison.Ordinal))
            throw new InvalidDataException("Registry maintenance must run manually on the owning plugin repository's main branch.");
        if (operation is not ("publish" or "cleanup"))
            throw new InvalidDataException("Registry maintenance operation must be publish or cleanup.");
        var replacements = Parse(input);
        using (var document = JsonDocument.Parse(Run("gh", true, "api", PackageEndpoint)))
        {
            if (document.RootElement.GetProperty("repository").GetProperty("full_name").GetString() != options.Repository)
                throw new InvalidDataException("The package must belong to the calling plugin repository.");
        }
        foreach (var replacement in replacements)
        {
            var filename = $"{options.PackageId}.{replacement.NewVersion}.nupkg";
            var digest = ReleaseDigest(replacement.Tag, filename);
            var existing = await registry.GetPackageDigestAsync(options.PackageId, replacement.NewVersion);
            if (existing is null && operation == "publish")
            {
                var scratch = Directory.CreateTempSubdirectory("skycd-registry-");
                try
                {
                    var package = github.Download(replacement.Tag, filename, scratch.FullName);
                    PackageInspector.Inspect(package, options.PackageId, replacement.NewVersion);
                    if (PackageInspector.Digest(package) != digest)
                        throw new InvalidDataException("The downloaded release asset differs from its published digest.");
                    Run("dotnet", false, "nuget", "push", package, "--source", "https://nuget.pkg.github.com/SkyCD/index.json", "--api-key", options.Get("GH_TOKEN"));
                }
                finally
                {
                    scratch.Delete(true);
                }
                for (var attempt = 0; attempt < 6 && existing is null; attempt++)
                {
                    existing = await registry.GetPackageDigestAsync(options.PackageId, replacement.NewVersion);
                    if (existing is null)
                        await Task.Delay(TimeSpan.FromSeconds(5));
                }
            }
            if (existing != digest)
                throw new InvalidDataException($"Registry package {replacement.NewVersion} is missing or differs from its release asset.");
            Console.WriteLine($"Verified {options.PackageId} {replacement.NewVersion}");
        }
        if (operation == "publish")
            return;

        var versions = RegistryVersions();
        foreach (var replacement in replacements)
        {
            if (!versions.TryGetValue(replacement.OldVersion, out var id))
                continue;
            Run("gh", false, "api", "-X", "DELETE", $"{PackageEndpoint}/versions/{id}");
            Console.WriteLine($"Removed superseded {options.PackageId} {replacement.OldVersion}");
        }
        versions = RegistryVersions();
        if (replacements.Any(replacement => versions.ContainsKey(replacement.OldVersion) || !versions.ContainsKey(replacement.NewVersion)))
            throw new InvalidDataException("Registry versions do not match the requested replacements.");
    }

    private string ReleaseDigest(string tag, string filename)
    {
        using var document = JsonDocument.Parse(Run("gh", true, "api", $"repos/{options.Repository}/releases/tags/{Uri.EscapeDataString(tag)}"));
        var release = document.RootElement;
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("tag_name").GetString() != tag)
            throw new InvalidDataException("Only assets from a published matching release may be mirrored.");
        var asset = release.GetProperty("assets").EnumerateArray().SingleOrDefault(item => item.GetProperty("name").GetString() == filename);
        if (asset.ValueKind == JsonValueKind.Undefined || asset.GetProperty("state").GetString() != "uploaded" ||
            asset.GetProperty("digest").GetString() is not { } digest || !Regex.IsMatch(digest, @"\Asha256:[0-9a-f]{64}\z"))
            throw new InvalidDataException("The replacement release does not provide a verified package digest.");
        return digest[7..];
    }

    private Dictionary<string, long> RegistryVersions()
    {
        using var document = JsonDocument.Parse(Run("gh", true, "api", "--paginate", "--slurp", PackageEndpoint + "/versions?per_page=100"));
        return document.RootElement.EnumerateArray().SelectMany(page => page.EnumerateArray())
            .ToDictionary(item => item.GetProperty("name").GetString()!, item => item.GetProperty("id").GetInt64(), StringComparer.OrdinalIgnoreCase);
    }
}
