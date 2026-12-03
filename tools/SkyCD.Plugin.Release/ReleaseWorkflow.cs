using System.Text.Json;

namespace SkyCD.Plugin.Release;

public sealed class ReleaseWorkflow(ReleaseOptions options, ICommandRunner commands, IGitHubReleaseClient github, INuGetRegistryClient registry)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private string Run(string executable, bool capture, params string[] arguments) => commands.Run(executable, options.RootDirectory, capture, arguments);

    public Task ExecuteAsync(string command) => command switch
    {
        "test" => TestAsync(),
        "pack" => PackAsync(),
        "verify" => VerifyAsync(),
        "publish" => PublishAsync(),
        _ => throw new ArgumentException("Unknown release command.", nameof(command)),
    };

    public void ValidateTag(string tag, string version)
    {
        if (tag != "v" + version)
            throw new InvalidDataException("The release tag does not match the project package version.");
        var tagged = Run("git", true, "rev-parse", $"refs/tags/{tag}^{{commit}}");
        if (tagged != Run("git", true, "rev-parse", "HEAD"))
            throw new InvalidDataException("The checked-out source must be the exact release tag commit.");
        Run("git", false, "merge-base", "--is-ancestor", tagged, "origin/main");
    }

    private void Extension(string variable, params string[] arguments)
    {
        var configured = options.Get(variable);
        if (configured.Length == 0)
            return;
        var path = options.LocalPath(configured);
        if (!File.Exists(path) || Path.GetExtension(path) != ".ps1")
            throw new InvalidDataException("Plugin extensions must be repository-local PowerShell scripts.");
        Run("pwsh", false, ["-NoLogo", "-NoProfile", "-File", path, .. arguments]);
    }

    public Task TestAsync()
    {
        var project = options.ProjectPath();
        Run("dotnet", false, "restore", project, "--locked-mode");
        Run("dotnet", false, "format", project, "--verify-no-changes", "--no-restore", "--verbosity", "minimal");
        // Auxiliary test projects do not necessarily reference the actual plugin project.
        Run("dotnet", false, "build", project, "--configuration", "Release", "--no-restore");
        var tests = options.LocalPath("tests");
        var suites = Directory.Exists(tests) ? Directory.GetFiles(tests, "*.Tests.csproj", SearchOption.AllDirectories) : [];
        foreach (var suite in suites.Order(StringComparer.Ordinal))
        {
            Run("dotnet", false, "restore", suite, "--locked-mode");
            var results = Path.Combine(options.Get("RUNNER_TEMP") is { Length: > 0 } temporary ? temporary : Path.GetTempPath(), "plugin-test-results", Path.GetFileNameWithoutExtension(suite));
            Run("dotnet", false, "test", suite, "--configuration", "Release", "--no-restore", "--results-directory", results, "--logger", "trx");
        }
        Extension("PLUGIN_TEST_SCRIPT", "-Configuration", "Release");
        return Task.CompletedTask;
    }

    private static bool HasAsset(ReleaseInfo? release, string filename)
    {
        if (release is null)
            return false;
        if (release.Draft)
            throw new InvalidDataException("Draft release assets cannot be selected for publication.");
        var count = release.AssetNames.Count(name => name == filename);
        if (count > 1)
            throw new InvalidDataException("The release contains duplicate package assets.");
        return count == 1;
    }

    public async Task<string> SelectPackageAsync(string? tag, string built, string destination, bool mirror)
    {
        var filename = Path.GetFileName(built);
        if (tag is not null && HasAsset(await github.GetAsync(tag), filename))
            return github.Download(tag, filename, destination);
        if (mirror)
            throw new InvalidDataException("Mirroring requires the existing published release asset.");
        var selected = Path.Combine(destination, filename);
        File.Copy(built, selected);
        return selected;
    }

    public async Task PackAsync()
    {
        var project = options.ProjectPath();
        Run("dotnet", false, "restore", project, "--locked-mode");
        var version = Run("dotnet", true, "msbuild", project, "-getProperty:PackageVersion");
        if (!ReleaseOptions.IsVersion(version))
            throw new InvalidDataException("The project PackageVersion is not a supported NuGet version.");
        var tag = options.ReleaseTag;
        if (tag is not null)
            ValidateTag(tag, version);
        var artifacts = options.LocalPath(".plugin-release-build");
        var selectedDirectory = options.LocalPath(".plugin-release-selected");
        if (Directory.Exists(artifacts) || Directory.Exists(selectedDirectory))
            throw new InvalidDataException("Release output directories must be empty before packing.");
        Directory.CreateDirectory(artifacts);
        Directory.CreateDirectory(selectedDirectory);
        Run("dotnet", false, "pack", project, "--configuration", "Release", "--no-restore", "--output", artifacts);
        var built = Path.Combine(artifacts, $"{options.PackageId}.{version}.nupkg");
        PackageInspector.Inspect(built, options.PackageId, version);
        var selected = await SelectPackageAsync(tag, built, selectedDirectory, options.Get("PLUGIN_VERSION").Length > 0);
        PackageInspector.Inspect(selected, options.PackageId, version);
        WriteManifest(selectedDirectory, new ReleaseManifest(options.PackageId, version, tag, Path.GetFileName(selected),
            PackageInspector.Digest(selected), options.PublicationAllowed, options.Repository));
    }

    public static void WriteManifest(string directory, ReleaseManifest manifest) =>
        File.WriteAllText(Path.Combine(directory, "release.json"), JsonSerializer.Serialize(manifest, JsonOptions));

    private static ReleaseManifest ReadManifest(string directory) =>
        JsonSerializer.Deserialize<ReleaseManifest>(File.ReadAllText(Path.Combine(directory, "release.json")), JsonOptions)
        ?? throw new InvalidDataException("The release manifest is missing.");

    public Task VerifyAsync()
    {
        var directory = options.Get("PLUGIN_ARTIFACT_DIRECTORY");
        var manifest = ReadManifest(directory);
        var package = options.LocalPath(manifest.Filename, directory);
        if (manifest.Repository != options.Repository || manifest.PackageId != options.PackageId)
            throw new InvalidDataException("The selected package does not match the caller repository.");
        PackageInspector.Inspect(package, options.PackageId, manifest.Version);
        if (PackageInspector.Digest(package) != manifest.Sha256)
            throw new InvalidDataException("The selected package does not match its verification manifest.");
        NativePackageInspector.Inspect(package, options.PackageId, options.Get("PLUGIN_NATIVE_PACKAGE_CHECK"));
        Extension("PLUGIN_PACKAGE_CHECK_SCRIPT", "-PackagePath", package);
        return Task.CompletedTask;
    }

    public async Task PublishAsync()
    {
        if (!options.PublicationAllowed)
            throw new InvalidDataException("Publishing is disabled for this event or was not explicitly requested.");
        var manifest = ReadManifest(options.RootDirectory);
        if (!manifest.Publish || manifest.Repository != options.Repository || manifest.Tag != options.ReleaseTag)
            throw new InvalidDataException("The artifact was not prepared for this publication request.");
        var package = options.LocalPath(manifest.Filename);
        PackageInspector.Inspect(package, manifest.PackageId, manifest.Version);
        var checksum = PackageInspector.Digest(package);
        if (manifest.Tag != "v" + manifest.Version || checksum != manifest.Sha256)
            throw new InvalidDataException("The selected package does not match its publication manifest.");
        var existing = await github.GetAsync(manifest.Tag);
        var asset = HasAsset(existing, manifest.Filename);
        if (asset)
        {
            var scratch = Directory.CreateTempSubdirectory("skycd-release-");
            try
            {
                var previous = github.Download(manifest.Tag, manifest.Filename, scratch.FullName);
                if (PackageInspector.Digest(previous) != checksum)
                    throw new InvalidDataException("The existing release asset differs; immutable assets cannot be replaced.");
            }
            finally
            {
                scratch.Delete(true);
            }
        }
        var registryDigest = await registry.GetPackageDigestAsync(manifest.PackageId, manifest.Version);
        if (registryDigest is not null && registryDigest != checksum)
            throw new InvalidDataException("The existing registry package differs; immutable versions cannot be replaced.");
        if (registryDigest is null)
        {
            // Concurrent conflicts fail closed: do not use --skip-duplicate.
            Run("dotnet", false, "nuget", "push", package, "--source", "https://nuget.pkg.github.com/SkyCD/index.json", "--api-key", options.Get("GH_TOKEN"));
        }
        if (existing is null)
            github.Create(manifest.Tag, package);
        else if (!asset)
            github.Upload(manifest.Tag, package);
    }
}
