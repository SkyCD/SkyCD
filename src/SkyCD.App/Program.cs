using CommandDotNet;
using CommandDotNet.Execution;
using SkyCD.Extensions.CommandDotNet.Console;
using SkyCD.Cli.Console;
using System.Threading.Tasks;
using NuGet.Versioning;
using System.Reflection;
using SkyCD.App.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Avalonia;
using DryIoc;
using Microsoft.Extensions.Logging;
using SkyCD.Cli;
using ExitCodes = SkyCD.Extensions.CommandDotNet.Execution.ExitCodes;
using SkyCD.App.Views;
using SkyCD.Logging;
using SkyCD.Presentation.Operations;
using SkyCD.UI.Localization;

namespace SkyCD.App;

sealed class Program
{
    internal static NuGetVersion HostVersion { get; } =
        NuGetVersion.Parse(typeof(Program).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);

    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length == 3 && args[0] == ElevatedCatalogSave.Command)
        {
            Environment.ExitCode = ElevatedCatalogSave.Commit(args[1], args[2]);
            return;
        }

        var localizer = AppContainer.CreateContainer().Resolve<ILocalizationService>();

        PlatformLoggerFactory.DefaultMinimumLevel = LogLevel.Information;
        if (args.Length > 0)
        {
            var startupArgs = args;
            int? cliExitCode = null;
            new AppRunner<RootCommand>()
                .ApplyConsoleFixes()
                .Configure(config => config.UseMiddleware((context, _) =>
                {
                    cliExitCode = TryRunStartupCli(startupArgs, context.Console, localizer, out args);
                    return Task.FromResult(cliExitCode ?? ExitCodes.Success);
                }, MiddlewareSteps.OnRunCompleted + 1))
                .Run();

            if (cliExitCode is { } exitCode)
            {
                Environment.ExitCode = exitCode;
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

    private static int? TryRunStartupCli(string[] args, IConsole console, ILocalizationService localizer,
        out string[] remainingArgs)
    {
        if (!TryParseLogLevel(args, out remainingArgs, out var minimumLogLevel))
        {
            console.Error.WriteLine(localizer.Get("core.message.cli.invalid_log_level"));
            return ExitCodes.InvalidArguments;
        }

        PlatformLoggerFactory.DefaultMinimumLevel = minimumLogLevel;
        if (remainingArgs.Length == 0)
        {
            return null;
        }

        var stdout = console.Out;
        var stderr = console.Error;
        var windows = OperatingSystem.IsWindows();
        var hasOutput = stdout != TextWriter.Null || stderr != TextWriter.Null;
        using var output = windows && !hasOutput ? new StringWriter() : null;
        using var capturedWriter = output is null ? null : TextWriter.Synchronized(output);
        var cliResult = CliEntryPoint.TryRun(remainingArgs, capturedWriter ?? stdout, capturedWriter ?? stderr);
        if (cliResult.Handled)
        {
            if (output is not null)
            {
                CliOutputWindow.ShowOutput(output.ToString());
            }

            return cliResult.ExitCode;
        }

        if (windows && hasOutput)
        {
            stderr.WriteLine(localizer.Format("core.message.cli.unknown_command", remainingArgs[0]));
            return ExitCodes.InvalidArguments;
        }

        return null;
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
        try
        {
            using var factory = new PlatformLoggerFactory();
            factory.CreateLogger<App>().Log(level, exception, "SkyCD failed during {Phase}", phase);
        }
        catch (Exception)
        {
            // Preserve the original recovery or crash path if the platform logger is unavailable.
            Trace.TraceError("SkyCD encountered a desktop failure and could not write to the platform log.");
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToDelegate(static message => Trace.WriteLine(DiagnosticSecretMasker.Sanitize(message)));
}
