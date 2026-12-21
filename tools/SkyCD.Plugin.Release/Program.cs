using SkyCD.Plugin.Release;

if (args is ["discover-standalone"] or ["release-standalone", _] or ["release-standalone", _, "--dry-run"])
{
    try
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri("https://api.github.com/"),
            Timeout = TimeSpan.FromSeconds(60),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SkyCD.Plugin.Release");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        if (Environment.GetEnvironmentVariable("GH_TOKEN") is { Length: > 0 } token)
            http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var batch = new StandaloneBatch(new CommandRunner(), http);
        if (args.Length == 1)
            await batch.DiscoverAsync();
        else
            await batch.ReleaseAsync(args[1], args.Length == 3);
        return 0;
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine(exception.Message);
        return 1;
    }
}

if (args.Length != 1 || args[0] is not ("test" or "pack" or "verify" or "publish" or "registry-maintenance"))
{
    Console.Error.WriteLine("Usage: SkyCD.Plugin.Release test|pack|verify|publish|registry-maintenance");
    return 2;
}

try
{
    var options = ReleaseOptions.FromEnvironment();
    var commands = new CommandRunner();
    using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };
    var github = new GitHubReleaseClient(options, commands, http);
    var registry = new NuGetRegistryClient(options, http);
    if (args[0] == "registry-maintenance")
        await new RegistryMaintenance(options, commands, github, registry).ExecuteAsync(options.Get("PLUGIN_REGISTRY_OPERATION"), options.Get("PLUGIN_REGISTRY_REPLACEMENTS"));
    else
        await new ReleaseWorkflow(options, commands, github, registry).ExecuteAsync(args[0]);
    return 0;
}
catch (Exception exception)
{
    // Command exceptions deliberately omit arguments, which can include a NuGet API key.
    Console.Error.WriteLine(exception.Message);
    return 1;
}
