using SkyCD.Plugin.Runtime.Hosting;
using AssembliesListFactory = SkyCD.Runtime.PluginMarketplace.Factories.AssembliesListFactory;
using NuGet.Versioning;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommandDotNet;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Cli.Enum;
using SkyCD.Cli.Execution;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Documents;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Console;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class CliCancellationTests
{
    [Theory]
    [InlineData("--help")]
    [InlineData("open")]
    public async Task AlreadyCancelledCommandReturnsCancellationExitCode(string command)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);

        var result = await host.TryRunAsync([command], new CancellationToken(canceled: true));

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Cancelled, result.ExitCode);
        Assert.Contains("cancel", error.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RunningPluginCommandReturnsCancellationExitCode()
    {
        using var workspace = new TestWorkspace();
        using var database = new DatabaseManager();
        database.Connect("default", workspace.Root);
        var repositories = new RepositoryManager(database);
        var manager = new PluginManager(
            NullLogger<PluginManager>.Instance,
            new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance, PluginRuntimeProfile.Options),
            new DiscoveredPluginFactory(),
            repositories.For<PluginDocument>());
        var waitingCommand = new WaitingCommand();
        var plugin = new DiscoveredPlugin
        {
            Id = "fixture.cancellation",
            Name = "Cancellation fixture",
            Version = new Version(1, 0),
            MinHostVersion = new NuGetVersion(3, 0, 0),
            FileName = "CancellationFixture.dll",
            Capabilities = [waitingCommand]
        };
        manager.ApplyDiscovery(new PluginDiscovery([plugin], []));
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var tokenSource = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var host = new CliHost(output, error, manager);

        var invocation = host.TryRunAsync(["fixture-wait"], tokenSource.Token);
        await waitingCommand.Started.Task.WaitAsync(tokenSource.Token);
        tokenSource.Cancel();
        var result = await invocation;

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Cancelled, result.ExitCode);
        Assert.Contains("cancel", error.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Command("fixture-wait")]
    private sealed class WaitingCommand : IConsolePluginCapability
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        [DefaultCommand]
        public async Task<int> Execute()
        {
            var token = CliCommandExecutionContextScope.Current!.CancellationToken;
            Started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return 0;
        }
    }
}
