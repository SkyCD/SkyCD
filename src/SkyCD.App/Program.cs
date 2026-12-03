using System;
using System.Diagnostics;
using Avalonia;
using Microsoft.Extensions.Logging;
using SkyCD.Cli;
using SkyCD.Logging;
using SkyCD.Presentation.Operations;
using SkyCD.Plugin.InternetSource.Ftp;
using SkyCD.Plugin.InternetSource.Smb;
using SkyCD.Plugin.InternetSource.WebDav;

namespace SkyCD.App;

sealed class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length == 3 && args[0] == ElevatedCatalogSave.Command)
        {
            Environment.ExitCode = ElevatedCatalogSave.Commit(args[1], args[2]);
            return;
        }

        if (OperatingSystem.IsWindows() && args.Length == 2 && args[0] == ElevatedSplitPublication.Command)
        {
            Environment.ExitCode = ElevatedSplitPublication.Publish(args[1]);
            return;
        }

        CliStdIo.EnsureConsoleAttached();

        var cliResult = args.Length == 0 ? null : CliEntryPoint.TryRun(
            args,
            stdout: CliStdIo.CreateOutputWriter(),
            stderr: CliStdIo.CreateErrorWriter(),
            bundledAssemblies:
            [
                typeof(FtpInternetSource).Assembly,
                typeof(SmbInternetSource).Assembly,
                typeof(WebDavInternetSource).Assembly
            ]);
        if (cliResult is { Handled: true })
        {
            Environment.ExitCode = (int)cliResult.ExitCode;
            return;
        }

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception exception)
        {
            LogDesktopFailure(LogLevel.Critical, "desktop lifetime", exception);
            throw;
        }
    }

    internal static void LogDesktopFailure(LogLevel level, string phase, Exception exception)
    {
        var details = SecretSanitizer.Sanitize(exception.ToString());
        try
        {
            using var factory = new PlatformLoggerFactory();
            factory.CreateLogger<App>().Log(level, "SkyCD failed during {Phase}: {Details}", phase, details);
        }
        catch (Exception)
        {
            // Preserve the original recovery or crash path if the platform logger is unavailable.
            Trace.TraceError("SkyCD failed during {0}: {1}", phase, details);
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
