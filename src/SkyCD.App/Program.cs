using System;
using Avalonia;
using SkyCD.Cli;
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

        if (args.Length > 0)
        {
            CliStdIo.EnsureConsoleAttached();
        }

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

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
