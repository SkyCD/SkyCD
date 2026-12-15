using SkyCD.Core.Localization;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Microsoft.Extensions.Logging;
using SkyCD.Cli;
using SkyCD.Cli.Enum;
using SkyCD.App.Views;
using SkyCD.Logging;
using SkyCD.Presentation.Operations;
using SkyCD.Presentation.Localization;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.UI.Components.Localization;
using SkyCD.UI.Localization;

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

        ComponentTranslations.Register(LocalizationService.Current);
        CoreTranslations.Register(LocalizationService.Current);
        LocalizationService.Current.RegisterEmbeddedCoreCatalog(
            typeof(AppUiKeys).Assembly, "SkyCD.Presentation.Translations.");
        if (Environment.GetEnvironmentVariable("SKYCD_I18N_DIRECTORY") is { Length: > 0 } userLanguageDirectory)
        {
            LocalizationService.Current.AddLanguagePacks(userLanguageDirectory);
        }

        var windowsConsoleAvailable = args.Length > 0 && CliStdIo.TryAttachWindowsConsole();

        if (!TryParseLogLevel(args, out args, out var minimumLogLevel))
        {
            CliStdIo.CreateErrorWriter().WriteLine(
                LocalizationService.Current.Get("core.message.cli.invalid_log_level"));
            Environment.ExitCode = (int)CliExitCodes.InvalidArguments;
            return;
        }

        PlatformLoggerFactory.DefaultMinimumLevel = minimumLogLevel;
        if (args.Length > 0)
        {
            var stdout = CliStdIo.CreateOutputWriter();
            var stderr = CliStdIo.CreateErrorWriter();
            using var output = OperatingSystem.IsWindows() && stdout == TextWriter.Null && stderr == TextWriter.Null
                ? new StringWriter()
                : null;
            using var capturedWriter = output is null ? null : TextWriter.Synchronized(output);
            var cliResult = CliEntryPoint.TryRun(
                args,
                capturedWriter ?? stdout,
                capturedWriter ?? stderr);
            if (cliResult.Handled)
            {
                if (output is not null)
                {
                    CliOutputWindow.ShowOutput(output.ToString());
                }

                Environment.ExitCode = (int)cliResult.ExitCode;
                return;
            }

            if (windowsConsoleAvailable)
            {
                stderr.WriteLine(LocalizationService.Current.Format("core.message.cli.unknown_command", args[0]));
                Environment.ExitCode = (int)CliExitCodes.InvalidArguments;
                return;
            }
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

    internal static bool TryParseLogLevel(string[] args, out string[] remainingArgs, out LogLevel level)
    {
        const string option = "--log-level";
        var remaining = new List<string>(args.Length);
        remainingArgs = args;
        level = LogLevel.Information;
        var seen = false;
        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (argument == "--")
            {
                remaining.AddRange(args[index..]);
                break;
            }

            var separateValue = argument.Equals(option, StringComparison.OrdinalIgnoreCase);
            if (!separateValue && !argument.StartsWith(option + "=", StringComparison.OrdinalIgnoreCase))
            {
                remaining.Add(argument);
                continue;
            }

            if (separateValue && ++index == args.Length)
            {
                return false;
            }

            var value = separateValue ? args[index] : argument[(option.Length + 1)..];
            if (seen)
            {
                return false;
            }

            if (value.Length == 1 && value[0] is >= '0' and <= '6')
            {
                // .NET levels increase with severity. CLI numbers increase with verbosity.
                level = (LogLevel)('6' - value[0]);
            }
            else if (!Enum.TryParse<LogLevel>(value, ignoreCase: true, out level)
                || !string.Equals(Enum.GetName(level), value, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            seen = true;
        }

        remainingArgs = remaining.ToArray();
        return true;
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
