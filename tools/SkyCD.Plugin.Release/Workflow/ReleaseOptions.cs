using System.Text.RegularExpressions;

namespace SkyCD.Plugin.Release;

public sealed class ReleaseOptions(IReadOnlyDictionary<string, string> environment, string rootDirectory)
{
    public const long MiB = 1024 * 1024;
    public static bool IsVersion(string value) => Regex.IsMatch(value, @"\A[0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z");
    public string RootDirectory { get; } = Path.GetFullPath(rootDirectory);
    public string Get(string name) => environment.TryGetValue(name, out var value) ? value : "";
    public string Repository => Get("GITHUB_REPOSITORY");
    public string PackageId
    {
        get
        {
            var value = Get("PLUGIN_PACKAGE_ID") is { Length: > 0 } configured ? configured : Repository.Split('/')[^1];
            if (!Regex.IsMatch(value, @"\A[A-Za-z0-9][A-Za-z0-9._-]*\z"))
                throw new InvalidDataException("Invalid plugin package ID.");
            return value;
        }
    }

    public bool PublicationAllowed => Get("PLUGIN_PUBLISH") == "true" &&
        ((Get("GITHUB_EVENT_NAME") == "push" && Get("GITHUB_REF_TYPE") == "tag") ||
         (Get("GITHUB_EVENT_NAME") == "workflow_dispatch" && Get("PLUGIN_VERSION").Length > 0));

    public string? ReleaseTag
    {
        get
        {
            var version = Get("PLUGIN_VERSION");
            if (version.Length > 0)
            {
                if (!IsVersion(version))
                    throw new InvalidDataException("The requested version must be a NuGet release version without a v prefix.");
                if (Get("GITHUB_REF_TYPE") == "tag" && Get("GITHUB_REF_NAME") != "v" + version)
                    throw new InvalidDataException("The requested version does not match the triggering tag.");
                return "v" + version;
            }
            if (Get("GITHUB_REF_TYPE") != "tag")
                return null;
            var tag = Get("GITHUB_REF_NAME");
            if (!tag.StartsWith('v') || !IsVersion(tag[1..]))
                throw new InvalidDataException("Release tags must have the form vMAJOR.MINOR.PATCH.");
            return tag;
        }
    }

    public string LocalPath(string value, string? root = null)
    {
        root = Path.GetFullPath(root ?? RootDirectory);
        var path = Path.GetFullPath(value, root);
        var relative = Path.GetRelativePath(root, path);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("Plugin paths must remain inside the plugin checkout.");
        // Resolve existing symbolic links so a repository-local hook cannot escape through a link.
        var current = root;
        foreach (var component in relative.Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, component);
            FileSystemInfo entry = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (entry.LinkTarget is not null)
            {
                var target = entry.ResolveLinkTarget(true)!.FullName;
                var targetRelative = Path.GetRelativePath(root, target);
                if (Path.IsPathRooted(targetRelative) || targetRelative == ".." || targetRelative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    throw new InvalidDataException("Plugin paths must remain inside the plugin checkout.");
                current = target;
            }
        }
        return current;
    }

    public string ProjectPath()
    {
        var configured = Get("PLUGIN_PROJECT");
        var candidates = configured.Length > 0 ? new[] { configured } : new[] { $"src/{PackageId}/{PackageId}.csproj", $"{PackageId}.csproj" };
        return candidates.Select(candidate => LocalPath(candidate)).FirstOrDefault(path => File.Exists(path) && Path.GetExtension(path) == ".csproj")
            ?? throw new InvalidDataException("Plugin project was not found.");
    }

    public static ReleaseOptions FromEnvironment() => new(
        Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>().ToDictionary(entry => (string)entry.Key, entry => (string)entry.Value!),
        Directory.GetCurrentDirectory());
}
