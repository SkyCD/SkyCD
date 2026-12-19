using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes;

internal static class RuntimeProcess
{
    internal static ProcessStartInfo CreateLaunch(string executable, IEnumerable<string> arguments,
        string workingDirectory, IReadOnlyDictionary<string, string?> defaults,
        IReadOnlyDictionary<string, string?>? environment)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        if (environment is not null) ApplyEnvironment(start, environment);
        ApplyEnvironment(start, defaults);
        return start;
    }

    internal static async Task StopAsync(Process process)
    {
        try { process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        await process.WaitForExitAsync(CancellationToken.None);
    }

    internal static Process? TryStart(ProcessStartInfo start)
    {
        try { return Process.Start(start); }
        catch (Win32Exception) { return null; }
    }

    private static void ApplyEnvironment(ProcessStartInfo start, IReadOnlyDictionary<string, string?> environment)
    {
        foreach (var (key, value) in environment)
        {
            if (value is null) start.Environment.Remove(key);
            else start.Environment[key] = value;
        }
    }

}
