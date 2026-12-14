using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes;

internal static class RuntimeProcess
{
    internal static async Task<int?> RunManagerAsync(RuntimeManagerLaunch launch, IReadOnlyList<string> arguments,
        string workingDirectory, IReadOnlyDictionary<string, string?>? environment, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(launch.ExecutablePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory
        };
        foreach (var argument in launch.PrefixArguments.Concat(arguments)) start.ArgumentList.Add(argument);

        if (environment is not null) ApplyEnvironment(start, environment);
        ApplyEnvironment(start, launch.Environment);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(5));

        using var process = StartManager(start);
        if (process is null) return null;
        try
        {
            await process.WaitForExitAsync(deadline.Token);
            return process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }
    }

    private static Process? StartManager(ProcessStartInfo start)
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

    internal static async Task<string?> RunAsync(string executable, IEnumerable<string> arguments,
        CancellationToken cancellationToken, string? pythonRoot = null, string? searchPath = null,
        bool cleanRuntimeEnvironment = false)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        if (searchPath is not null) start.Environment["PATH"] = searchPath;
        if (cleanRuntimeEnvironment)
        {
            start.Environment.Remove("NODE_OPTIONS");
            start.Environment.Remove("NODE_PATH");
        }

        if (pythonRoot is not null)
        {
            foreach (var name in new[] { "UV_PYTHON", "UV_PYTHON_INSTALL_MIRROR", "UV_PYTHON_DOWNLOADS_JSON_URL",
                         "UV_PYTHON_INSTALL_BIN", "UV_NO_MANAGED_PYTHON", "UV_PYTHON_PREFERENCE", "VIRTUAL_ENV",
                         "CONDA_PREFIX", "PYTHONHOME", "PYTHONPATH" })
                start.Environment.Remove(name);
            start.Environment["UV_PYTHON_INSTALL_DIR"] = pythonRoot;
            start.Environment["UV_PYTHON_NO_REGISTRY"] = "true";
            start.Environment["UV_PYTHON_DOWNLOADS"] = "automatic";
            start.Environment["UV_CACHE_DIR"] = System.IO.Path.Combine(pythonRoot, ".cache");
        }

        using var process = Process.Start(start);
        if (process is null) return null;
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errors = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            await errors;
            return process.ExitCode == 0 ? (await output).Trim() : null;
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
            }
        }
    }
}
