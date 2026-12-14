using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Plugin.Runtime.ExternalRuntimes;

internal static class RuntimeProcess
{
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
