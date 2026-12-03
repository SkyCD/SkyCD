using SkyCD.Plugin.Release;

if (args.Length != 1 || args[0] is not ("test" or "pack" or "verify" or "publish"))
{
    Console.Error.WriteLine("Usage: SkyCD.Plugin.Release test|pack|verify|publish");
    return 2;
}

try
{
    var options = ReleaseOptions.FromEnvironment();
    var commands = new CommandRunner();
    using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };
    var workflow = new ReleaseWorkflow(options, commands,
        new GitHubReleaseClient(options, commands, http), new NuGetRegistryClient(options, http));
    await workflow.ExecuteAsync(args[0]);
    return 0;
}
catch (Exception exception)
{
    // Command exceptions deliberately omit arguments, which can include a NuGet API key.
    Console.Error.WriteLine(exception.Message);
    return 1;
}
