using System;
using System.Diagnostics;
using System.IO;
using SkyCD.App.DependencyInjection.Registrators;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class StartupSubsystemTests
{
    [Fact]
    public void DesktopEntryPointUsesWindowsGuiSubsystem()
    {
        using var assembly = File.OpenRead(typeof(Program).Assembly.Location);
        using var reader = new PEReader(assembly);

        Assert.Equal(Subsystem.WindowsGui, reader.PEHeaders.PEHeader?.Subsystem);
    }

    [Fact]
    public async Task GatheredDesktopExecutableCanListPlugins()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "SkyCD.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var appDirectory = Path.Combine(root.FullName, "src", "SkyCD.App", "bin", configuration, "net10.0");
        Assert.True(File.Exists(Path.Combine(appDirectory, "libraries", "Couchbase.Lite.Support.NetDesktop.dll")));
        var databaseDirectory = Directory.CreateTempSubdirectory("skycd-gathered-cli-");
        try
        {
            var appPath = PrepareIsolatedExecutable(appDirectory, databaseDirectory.FullName);
            var pluginState = Path.Combine(databaseDirectory.FullName, "plugin-state");
            var pluginDirectory = Path.Combine(pluginState, "plugins", "catalog", "lib", "net10.0");
            Directory.CreateDirectory(pluginDirectory);
            const string fixtureAssembly = "SkyCD.Plugin.Sample.CatalogFixture.dll";
            File.Copy(Path.Combine(AppContext.BaseDirectory, fixtureAssembly),
                Path.Combine(pluginDirectory, fixtureAssembly));

            var startInfo = new ProcessStartInfo(appPath)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(appPath)!,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add("plugins");
            startInfo.ArgumentList.Add("list");
            startInfo.ArgumentList.Add("--json");
            startInfo.Environment["SKYCD_PLUGIN_STATE_DIRECTORY"] = pluginState;

            using var process = Process.Start(startInfo)!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
                Assert.True(process.ExitCode == 0, $"The built application could not list plugins: {await stderr}");
                var output = await stdout;
                Assert.Contains("\"cliCommands\"", output);
                Assert.Contains("\"PluginId\": \"SkyCD.TestFixtures.Catalog\"", output);
                Assert.True(Directory.Exists(Path.Combine(databaseDirectory.FullName, "default.cblite2")));
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    await process.WaitForExitAsync();
                }
            }
        }
        finally
        {
            databaseDirectory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("--version", 0, "SkyCD ")]
    [InlineData("/?", 0, "Usage")]
    [InlineData("/h", 0, "Usage")]
    [InlineData("unknown-skycd-command", 2, "Unknown command 'unknown-skycd-command'")]
    [InlineData("nežinomas-命令", 2, "Unknown command 'nežinomas-命令'")]
    public async Task WindowsDesktopExecutableHandlesTerminalCommands(string argument, int exitCode, string expectedText)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var databaseDirectory = Directory.CreateTempSubdirectory("skycd-cli-");
        try
        {
            var appPath = PrepareIsolatedExecutable(AppContext.BaseDirectory, databaseDirectory.FullName);
            var startInfo = new ProcessStartInfo(appPath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            startInfo.ArgumentList.Add(argument);

            using var process = Process.Start(startInfo)!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
                Assert.Equal(exitCode, process.ExitCode);
                Assert.Contains(expectedText, exitCode == 0 ? await stdout : await stderr);
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    await process.WaitForExitAsync();
                }
            }
        }
        finally
        {
            databaseDirectory.Delete(recursive: true);
        }
    }
    private static string PrepareIsolatedExecutable(string source, string databaseDirectory)
    {
        var appDirectory = Path.Combine(databaseDirectory, "app");
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(appDirectory, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }

        File.WriteAllText(Path.Combine(appDirectory, Path.GetFileName(CouchbaseServiceRegistrator.RecoveryLocationFile)),
            databaseDirectory);
        return Path.Combine(appDirectory, "SkyCD.App.exe");
    }

}
