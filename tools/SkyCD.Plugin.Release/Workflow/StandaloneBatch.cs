using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SkyCD.Plugin.Release.Exceptions;

namespace SkyCD.Plugin.Release;

internal sealed class StandaloneBatch(ICommandRunner commands, HttpClient http)
{
    private static readonly Regex RepositoryName = new(@"^SkyCD/SkyCD\.Plugin\.[A-Za-z0-9_.-]+\z", RegexOptions.CultureInvariant);
    private static readonly Regex StableVersion = new(@"^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z", RegexOptions.CultureInvariant);
    private static readonly Regex PrereleaseVersion = new(@"^\d+\.\d+\.\d+-[A-Za-z0-9.-]+\z", RegexOptions.CultureInvariant);
    private static readonly Regex VersionProperty = new(@"<(Version|PackageVersion)>([^<]+)</\1>", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Passing = ["success", "neutral", "skipped"];
    private static readonly TimeSpan PollTimeout = TimeSpan.FromMinutes(25);

    public async Task DiscoverAsync()
    {
        var repositories = await PagesAsync("orgs/SkyCD/repos?type=public");
        var result = JsonSerializer.Serialize(repositories.Where(IsActive)
            .Select(repo => Value(repo, "full_name")).Where(name => RepositoryName.IsMatch(name)).Order(StringComparer.Ordinal));
        Console.WriteLine(result);
        Append("GITHUB_OUTPUT", $"repositories={result}");
    }

    public async Task<string> ReleaseAsync(string repository, bool dryRun)
    {
        try
        {
            if (!RepositoryName.IsMatch(repository))
                throw new StandaloneBatchException("Only standalone SkyCD plugin repositories are supported.");
            var result = await ReleaseRepositoryAsync(repository, dryRun);
            Console.WriteLine(result);
            Append("GITHUB_STEP_SUMMARY", result);
            return result;
        }
        catch (Exception exception)
        {
            Append("GITHUB_STEP_SUMMARY", $"Failed {repository}: {exception.Message}");
            throw;
        }
    }

    private async Task<string> ReleaseRepositoryAsync(string repository, bool dryRun)
    {
        var endpoint = $"repos/{repository}";
        var metadata = await ApiAsync(endpoint);
        if (!IsActive(metadata))
            return $"Skipped {repository}: archived, forked or disabled";

        var package = Value(metadata, "name");
        var branch = Value(metadata, "default_branch");
        var baseQuery = $"base={Uri.EscapeDataString(branch)}";
        var published = await PublishedAsync(endpoint, package);
        using var workspace = new StandaloneBatchWorkspace();
        var root = workspace.Root;
        string Git(params string[] args) => commands.Run("git", root, true, args);
        Git("clone", "--quiet", "--no-checkout", Value(metadata, "clone_url"), ".");
        var head = Git("rev-parse", $"origin/{branch}");
        Git("checkout", "--quiet", "--detach", head);
        if (!Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories).Any())
            return $"Skipped {repository}: no plugin project yet";

        var (files, primary) = ReadVersionFiles(root, package);
        var declared = files.Values.SelectMany(text => VersionProperty.Matches(text).Select(match => match.Groups[2].Value)).ToArray();
        var tags = Lines(Git("tag", "--list", "v*")).Select(tag => tag[1..]).Where(tag => StableVersion.IsMatch(tag)).ToArray();
        var properties = VersionProperty.Matches(primary);
        var current = properties.FirstOrDefault(match => match.Groups[1].Value == "PackageVersion")?.Groups[2].Value
            ?? properties.FirstOrDefault(match => match.Groups[1].Value == "Version")?.Groups[2].Value
            ?? ResolveInheritedVersion(declared);
        if (PrereleaseVersion.IsMatch(current))
            return $"Skipped {repository}: {current} is a prerelease version";
        ParseVersion(current);
        if (tags.Contains(current) && !published.Contains(current))
        {
            Git("merge-base", "--is-ancestor", $"v{current}", head);
            return dryRun ? $"Would wait for existing {repository} v{current}"
                : await WaitForReleaseAsync(endpoint, package, current);
        }

        var latest = published.MaxBy(ParseVersion);
        if (latest is not null)
        {
            Git("merge-base", "--is-ancestor", $"v{latest}", head);
            if (!Lines(Git("diff", "--name-only", $"v{latest}", head)).Any(IsPackageChange))
                return $"Skipped {repository}: no package changes since v{latest}";
        }

        var target = NextMinor(declared.Concat(tags).Concat(published));
        string? mergedSha = null;
        if (!tags.Contains(current) && !published.Contains(current))
        {
            var prior = await PagesAsync($"{endpoint}/pulls?state=closed&{baseQuery}&sort=updated&direction=desc");
            var merged = prior.FirstOrDefault(pull => Value(pull.GetProperty("head"), "ref") == $"automation/release-v{current}"
                && pull.GetProperty("merged_at").ValueKind != JsonValueKind.Null);
            if (merged.ValueKind != JsonValueKind.Undefined)
            {
                var detail = await ApiAsync($"{endpoint}/pulls/{merged.GetProperty("number").GetInt32()}");
                mergedSha = Value(detail, "merge_commit_sha");
                Git("merge-base", "--is-ancestor", mergedSha, head);
                ValidateBump(root, package, head, mergedSha, current);
                target = current;
            }
        }

        Console.WriteLine($"{repository}: {current} -> {target}");
        if (dryRun)
            return $"Would release {repository} v{target}";

        if (mergedSha is null)
        {
            var releaseBranch = $"automation/release-v{target}";
            var refs = await ApiAsync($"{endpoint}/git/matching-refs/heads/{releaseBranch}");
            var existing = refs.EnumerateArray().FirstOrDefault(reference => Value(reference, "ref") == $"refs/heads/{releaseBranch}");
            string commit;
            if (existing.ValueKind != JsonValueKind.Undefined)
            {
                commit = Value(existing.GetProperty("object"), "sha");
                Git("fetch", "--quiet", "origin", releaseBranch);
                ValidateBump(root, package, head, commit, target);
            }
            else
            {
                var tree = await ApiAsync($"{endpoint}/git/trees", new
                {
                    base_tree = Git("rev-parse", "HEAD^{tree}"),
                    tree = files.Select(file => new { path = file.Key, mode = "100644", type = "blob", content = Bump(file.Value, target) }),
                });
                var created = await ApiAsync($"{endpoint}/git/commits", new
                {
                    message = $"[2650] Bump plugin minor version to {target}",
                    tree = Value(tree, "sha"),
                    parents = new[] { head },
                });
                commit = Value(created, "sha");
                await ApiAsync($"{endpoint}/git/refs", new { @ref = $"refs/heads/{releaseBranch}", sha = commit });
            }

            var pulls = await PagesAsync($"{endpoint}/pulls?state=open&head={Uri.EscapeDataString($"SkyCD:{releaseBranch}")}&{baseQuery}");
            var pull = pulls.Count > 0 ? pulls[0] : await ApiAsync($"{endpoint}/pulls", new
            {
                title = $"Bump plugin minor version to {target}",
                head = releaseBranch,
                @base = branch,
                body = $"Prepare v{target} for the standalone plugin release batch.\n\nTracking: SkyCD/SkyCD#2650. Existing checks and review requirements must pass before tagging.",
            });
            Console.WriteLine(Value(pull, "html_url"));
            mergedSha = await WaitForMergeAsync(endpoint, pull.GetProperty("number").GetInt32(), commit);
        }

        await ApiAsync($"{endpoint}/git/refs", new { @ref = $"refs/tags/v{target}", sha = mergedSha });
        return await WaitForReleaseAsync(endpoint, package, target);
    }

    private async Task<string> WaitForMergeAsync(string endpoint, int number, string expectedSha)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < PollTimeout)
        {
            var pull = await ApiAsync($"{endpoint}/pulls/{number}");
            if (Value(pull.GetProperty("head"), "sha") != expectedSha)
                throw new StandaloneBatchException($"Release PR #{number} changed after preparation.");
            if (pull.GetProperty("merged").GetBoolean())
                return Value(pull, "merge_commit_sha");
            if (Value(pull, "state") != "open")
                throw new StandaloneBatchException($"Release PR #{number} was closed without merging.");

            var commit = $"{endpoint}/commits/{expectedSha}";
            var checks = await PagesAsync($"{commit}/check-runs", "check_runs");
            var suites = await PagesAsync($"{commit}/check-suites", "check_suites");
            var statuses = await ApiAsync($"{commit}/status");
            var status = Value(statuses, "state");
            if (checks.Any(check => Value(check, "status") == "completed" && !Passed(check)) || status is "failure" or "error")
                throw new StandaloneBatchException($"Release PR #{number} has failing checks or statuses.");

            if (checks.Any(check => Value(check, "conclusion") == "success") && checks.All(Passed)
                && suites.Count > 0 && suites.All(Passed)
                && (statuses.GetProperty("total_count").GetInt32() == 0 || status == "success")
                && Value(pull, "mergeable_state") == "clean")
            {
                var merged = await ApiAsync($"{endpoint}/pulls/{number}/merge",
                    new { sha = expectedSha, merge_method = "squash" }, HttpMethod.Put);
                if (!merged.GetProperty("merged").GetBoolean())
                    throw new StandaloneBatchException($"GitHub declined to merge release PR #{number}.");
                return Value(merged, "sha");
            }

            Console.WriteLine($"Waiting for checks and review on {endpoint}#{number}");
            await Task.Delay(TimeSpan.FromSeconds(30));
        }

        throw new StandaloneBatchException($"Release PR #{number} still needs checks or review.");
    }

    private async Task<string> WaitForReleaseAsync(string endpoint, string package, string target)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < PollTimeout)
        {
            if ((await PublishedAsync(endpoint, package)).Contains(target))
                return $"Published {package} v{target}";
            Console.WriteLine($"Waiting for {package} v{target} release asset");
            await Task.Delay(TimeSpan.FromSeconds(30));
        }

        throw new StandaloneBatchException($"{package} v{target} has not published. Inspect its tag workflow before retrying.");
    }

    private async Task<string[]> PublishedAsync(string endpoint, string package)
    {
        var releases = await PagesAsync($"{endpoint}/releases");
        return releases.Where(release => !release.GetProperty("draft").GetBoolean() && !release.GetProperty("prerelease").GetBoolean())
            .Select(release => (Tag: Value(release, "tag_name"), Release: release))
            .Where(item => item.Tag.StartsWith('v') && StableVersion.IsMatch(item.Tag[1..])
                && item.Release.GetProperty("assets").EnumerateArray().Any(asset => Value(asset, "name") == $"{package}.{item.Tag[1..]}.nupkg"))
            .Select(item => item.Tag[1..]).ToArray();
    }

    private void ValidateBump(string root, string package, string head, string commit, string target)
    {
        string Git(params string[] args) => commands.Run("git", root, true, args);
        var parent = Git("rev-parse", $"{commit}^");
        Git("merge-base", "--is-ancestor", parent, head);
        Git("checkout", "--quiet", "--detach", parent);
        Dictionary<string, string> expected;
        try
        {
            expected = ReadVersionFiles(root, package).Files;
        }
        finally
        {
            Git("checkout", "--quiet", "--detach", head);
        }

        var changed = Lines(Git("diff", "--name-only", parent, commit));
        if (!changed.ToHashSet(StringComparer.Ordinal).SetEquals(expected.Keys) || expected.Any(file =>
            Normalize(Git("show", $"{commit}:{file.Key}")) != Normalize(Bump(file.Value, target))))
            throw new StandaloneBatchException("Existing release commit differs from the expected version-only bump.");
    }

    private static (Dictionary<string, string> Files, string Primary) ReadVersionFiles(string root, string package)
    {
        var candidates = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(path => !path.StartsWith(".git/", StringComparison.Ordinal)
                && !path.Split('/').Contains("tests")
                && (Path.GetFileName(path) == "Directory.Build.props"
                    || (path.EndsWith(".csproj", StringComparison.Ordinal) && (!path.Contains('/') || path.StartsWith("src/", StringComparison.Ordinal)))))
            .Order(StringComparer.Ordinal);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        string? primary = null;
        foreach (var path in candidates)
        {
            var text = File.ReadAllText(Path.Combine(root, path));
            if (XDocument.Parse(text).Descendants("IsPackable").FirstOrDefault()?.Value == "false")
                continue;
            if (Path.GetFileName(path) == $"{package}.csproj")
                primary = primary is null ? text : throw new StandaloneBatchException("Multiple primary plugin projects found.");
            var matches = VersionProperty.Matches(text);
            if (matches.Count == 0)
                continue;
            files.Add(path, text);
        }

        if (files.Count == 0 || primary is null)
            throw new StandaloneBatchException("No supported plugin project or version properties found.");
        return (files, primary);
    }

    private async Task<List<JsonElement>> PagesAsync(string endpoint, string? key = null)
    {
        var result = new List<JsonElement>();
        var separator = endpoint.Contains('?') ? '&' : '?';
        for (var page = 1; ; page++)
        {
            var response = await ApiAsync($"{endpoint}{separator}per_page=100&page={page}");
            var values = key is null ? response : response.GetProperty(key);
            result.AddRange(values.EnumerateArray());
            if (values.GetArrayLength() < 100)
                return result;
        }
    }

    private async Task<JsonElement> ApiAsync(string endpoint, object? body = null, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? (body is null ? HttpMethod.Get : HttpMethod.Post), endpoint);
        if (body is not null)
            request.Content = System.Net.Http.Json.JsonContent.Create(body);
        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
            throw new StandaloneBatchException($"GitHub request failed for {endpoint}: {(int)response.StatusCode} {response.ReasonPhrase}.");
        using var result = JsonDocument.Parse(await response.Content.ReadAsStreamAsync());
        return result.RootElement.Clone();
    }

    private static bool IsActive(JsonElement repo) => !repo.GetProperty("archived").GetBoolean()
        && !repo.GetProperty("fork").GetBoolean() && !repo.GetProperty("disabled").GetBoolean() && !repo.GetProperty("private").GetBoolean();

    private static bool Passed(JsonElement check) => Value(check, "status") == "completed" && Passing.Contains(Value(check, "conclusion"));
    private static bool IsPackageChange(string path) => !path.StartsWith(".github/", StringComparison.Ordinal) && !path.StartsWith("tests/", StringComparison.Ordinal);
    private static string[] Lines(string output) => output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
    private static string Value(JsonElement element, string property) => element.GetProperty(property).GetString() ?? "";
    private static string Bump(string text, string target) => VersionProperty.Replace(text, match => $"<{match.Groups[1].Value}>{target}</{match.Groups[1].Value}>");

    private static Version ParseVersion(string version) => StableVersion.IsMatch(version) && Version.TryParse(version, out var parsed)
        ? parsed : throw new StandaloneBatchException($"Expected a stable major.minor.patch version, got '{version}'.");

    private static string NextMinor(IEnumerable<string> versions)
    {
        var highest = versions.Select(ParseVersion).Max() ?? throw new StandaloneBatchException("No stable versions were found.");
        return $"{highest.Major}.{checked(highest.Minor + 1)}.0";
    }

    private static string ResolveInheritedVersion(string[] declared)
    {
        var unique = declared.Distinct(StringComparer.Ordinal).ToArray();
        return unique.Length == 1 ? unique[0] : throw new StandaloneBatchException("Ambiguous inherited version.");
    }

    private static void Append(string variable, string text)
    {
        if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } path)
            File.AppendAllText(path, text + Environment.NewLine);
    }
}
