using System.Diagnostics;
using SkyCD.Plugin.Release.Exceptions;

namespace SkyCD.Plugin.Release;

public sealed class CommandRunner : ICommandRunner
{
    public string Run(string executable, string workingDirectory, bool capture, params string[] arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = capture,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start the release command.");
        var output = capture ? process.StandardOutput.ReadToEnd() : "";
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new ReleaseCommandException(executable, process.ExitCode);
        return output.Trim();
    }
}
