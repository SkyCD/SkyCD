using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using Couchbase.Lite.Logging;

namespace SkyCD.Cli;

public static class CliEntryPoint
{
    public static CliRunResult TryRun(
        string[] args,
        TextWriter? stdout = null,
        TextWriter? stderr = null,
        IReadOnlyCollection<Assembly>? bundledAssemblies = null)
    {
        ConfigureCouchbaseLogging();

        using var cts = new CancellationTokenSource();
        ConsoleCancelEventHandler? handler = null;
        handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cts.Cancel();
        };

        System.Console.CancelKeyPress += handler;
        try
        {
            if (args.Length > 0)
            {
                CliHost.LoadProfileLanguage(stderr ?? System.Console.Error);
            }

            var host = new CliHost(
                stdout ?? System.Console.Out,
                stderr ?? System.Console.Error,
                bundledAssemblies);
            return host.TryRunAsync(args, cts.Token).GetAwaiter().GetResult();
        }
        finally
        {
            System.Console.CancelKeyPress -= handler;
        }
    }

    private static void ConfigureCouchbaseLogging()
    {
        LogSinks.Console = null;
        LogSinks.Custom = new StandardErrorLogSink();
    }

    private sealed class StandardErrorLogSink() : BaseLogSink(LogLevel.Verbose)
    {
        protected override void WriteLog(LogLevel level, LogDomain domain, string message) =>
            System.Console.Error.WriteLine(message);
    }
}
