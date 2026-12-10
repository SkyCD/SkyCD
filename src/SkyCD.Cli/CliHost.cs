using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CommandDotNet;
using Couchbase.Lite;
using DryIoc;
using LiteCore.Interop;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Cli.DependencyInjection;
using SkyCD.Cli.Console;
using SkyCD.Cli.Console.FileFormats;
using SkyCD.Cli.Console.Plugins;
using SkyCD.Cli.Enum;
using SkyCD.Cli.Extensions;
using SkyCD.Cli.Exceptions;
using SkyCD.Cli.Execution;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.SDK.Capabilities.Cli;
using SkyCD.Core.DependencyInjection;
using SkyCD.Core.DependencyInjection.Registrators;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using SkyCD.Plugin.Runtime.Configuration;
using SkyCD.Plugin.Runtime.Installation;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Core.Versioning;

namespace SkyCD.Cli;

public sealed class CliHost(
    TextWriter stdout,
    TextWriter stderr,
    IReadOnlyCollection<Assembly>? bundledAssemblies = null)
{
    private sealed record SystemCommandNamespace(
        string BasePath,
        string[]? Subcommands = null);

    private static readonly SystemCommandNamespace[] SystemCommandNamespaces = DiscoverSystemCommandNamespaces();
    private static readonly string[] SystemCommandPaths = BuildSystemCommandPaths();

    private static readonly HashSet<string> SystemCommandPathSet =
        SystemCommandPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static readonly Lock ConsoleRedirectLock = new();
    private static readonly Lock PluginRuntimeLock = new();

    private readonly JsonSerializerOptions jsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly PluginManager? pluginManagerOverride;

    internal CliHost(TextWriter stdout, TextWriter stderr, PluginManager pluginManager)
        : this(stdout, stderr)
    {
        pluginManagerOverride = pluginManager;
    }

    internal JsonSerializerOptions JsonOptions => jsonOptions;

    public Task<CliRunResult> TryRunAsync(string[] args, CancellationToken cancellationToken = default) =>
        TryRunAsync(args, cancellationToken, requiredCommandPath: null);

    internal Task<CliRunResult> TryRunRegisteredCommandAsync(
        string commandPath, string[] args, CancellationToken cancellationToken) =>
        TryRunAsync(args, cancellationToken, requiredCommandPath: commandPath);

    private async Task<CliRunResult> TryRunAsync(
        string[] args, CancellationToken cancellationToken, string? requiredCommandPath)
    {
        if (args.Length == 0)
        {
            return new CliRunResult { Handled = false, ExitCode = CliExitCodes.Success };
        }

        if (cancellationToken.IsCancellationRequested)
        {
            await stderr.WriteLineAsync("Operation cancelled.");
            return new CliRunResult { Handled = true, ExitCode = CliExitCodes.Cancelled };
        }

        using var cliServiceProvider = CreateCliExecutionServiceProvider();
        var (jsonOutput, commandTokens) = ExtractJsonFlag(args);
        var routedTokens = ExpandCompositeCommandToken(commandTokens);

        if (requiredCommandPath is null && routedTokens.Count == 1 && IsVersionToken(routedTokens[0]))
        {
            await stdout.WriteLineAsync(GetVersionText());
            return new CliRunResult { Handled = true, ExitCode = CliExitCodes.Success };
        }

        if (requiredCommandPath is null &&
            TryGetConcatenatedSubcommandHint(routedTokens, out var invalidCommandEarly, out var suggestedCommandEarly))
        {
            await stderr.WriteLineAsync(
                $"Unknown command '{invalidCommandEarly}'. Did you mean '{suggestedCommandEarly}'?");
            return new CliRunResult { Handled = true, ExitCode = CliExitCodes.InvalidArguments };
        }

        if (requiredCommandPath is null &&
            ShouldHandleWithSystemRunner(routedTokens) && CanRunWithoutPluginRuntime(routedTokens))
        {
            var systemRunnerTokens = NormalizeImplicitNamespaceHelp(routedTokens);
            var lightweightFileFormatManager = cliServiceProvider.Resolve<FileFormatManager>();
            using var lightweightRegistry = new CliContributionRegistry();
            lightweightRegistry.Register(GetSystemCapabilities());
            var exitCode = await ExecuteSystemCommandAsync(
                systemRunnerTokens,
                jsonOutput,
                lightweightFileFormatManager,
                lightweightRegistry,
                [],
                null,
                cancellationToken);
            return new CliRunResult { Handled = true, ExitCode = exitCode };
        }

        var pluginPath = IncludeLegacyMarketplaceFolder(
            TryReadPluginPathFromAppSettings(cliServiceProvider),
            PluginServiceRegistrator.CreatePluginInstallLayout().PluginRoot);
        string? pluginDiscoveryBusyMessage = null;
        IReadOnlyList<DiscoveredPlugin> discoveredPlugins = [];
        IReadOnlyList<CliPluginInventoryEntry> pluginInventory = [];
        FileFormatManager fileFormatManager = null!;
        lock (PluginRuntimeLock)
        {
            var pluginManager = pluginManagerOverride ?? ServiceProvider.Resolve<PluginManager>();
            // An embedding host (the desktop app's in-process MCP bridge) already registered plugin services;
            // swapping the container here would leave the host's plugin instances and contribution managers
            // stale, so the CLI reuses the registered state instead.
            if (pluginManagerOverride is null && !ServiceProvider.ArePluginsRegistered)
            {
                // Staged catalog installs and updates become visible to assembly discovery only here, before the scan.
                PluginServiceRegistrator.ApplyPendingOperationsBeforeDiscoveryAsync(
                        ServiceProvider.Resolve<IPluginPackageInstaller>())
                    .GetAwaiter()
                    .GetResult();
                var hostVersionProvider = ServiceProvider.Resolve<HostVersionProvider>();
                foreach (var assembly in bundledAssemblies ?? [])
                {
                    pluginManager.RegisterBundledAssembly(assembly);
                }

                var localizer = LocalizationService.Current;
                ServiceProvider.RegisterInstance<PluginTranslationResolver>(
                    namespaceName => new ScopedTranslationProvider(localizer.ForNamespace(namespaceName)));
                var translations = new PluginTranslationRegistry(localizer, NullLogger<PluginTranslationRegistry>.Instance);
                pluginDiscoveryBusyMessage = TryDiscoverPlugins(
                    () => pluginManager.Discover(pluginPath ?? string.Empty, hostVersionProvider.Current));
                if (pluginDiscoveryBusyMessage is null)
                {
                    translations.Refresh(pluginManager.AvailablePlugins);
                    ServiceProvider.ReregisterPluginsService();
                    ServiceProvider.Resolve<PluginConfigurationManager>().RefreshConsumers();
                }
            }

            if (pluginDiscoveryBusyMessage is null)
            {
                discoveredPlugins = pluginManager.Plugins.ToArray();
                if (routedTokens is [var group, var action, ..] &&
                    group.Equals("plugins", StringComparison.OrdinalIgnoreCase) &&
                    action.Equals("list", StringComparison.OrdinalIgnoreCase))
                {
                    pluginInventory = CliPluginInventoryEntry.Capture(pluginManager, discoveredPlugins);
                }

                fileFormatManager = ServiceProvider.Resolve<FileFormatManager>();
            }
        }

        if (pluginDiscoveryBusyMessage is not null)
        {
            await stderr.WriteLineAsync(pluginDiscoveryBusyMessage);
            return new CliRunResult { Handled = true, ExitCode = CliExitCodes.CommandFailed };
        }
        using var registry = new CliContributionRegistry();
        var pluginCapabilities = discoveredPlugins
            .SelectMany(static plugin => plugin.Capabilities)
            .OfType<ICliPluginCapability>().ToArray();
        registry.Register(GetSystemCapabilities().Concat(pluginCapabilities));

        // Do not fail built-in CLI command execution when optional plugin CLI
        // contributions are invalid. Invalid contributions are skipped by registry.

        // A named tool selects the registered command before its arguments are considered.
        var commandTokensToResolve = requiredCommandPath is null
            ? routedTokens
            : routedTokens.Take(requiredCommandPath.Count(character => character == ' ') + 1).ToArray();
        var pluginCommand = registry.ResolveCommand(commandTokensToResolve, out var consumedTokens);
        if (pluginCommand is not null && (requiredCommandPath is null ||
            string.Equals(pluginCommand.CommandPath, requiredCommandPath, StringComparison.OrdinalIgnoreCase)))
        {
            var collisions = registry.GetCollisionErrors(pluginCommand.CommandPath);
            if (collisions.Count > 0)
            {
                foreach (var collision in collisions)
                {
                    await stderr.WriteLineAsync(collision);
                }

                return new CliRunResult { Handled = true, ExitCode = CliExitCodes.ConfigurationError };
            }

            var pluginArgs = routedTokens.Skip(consumedTokens).ToArray();
            var context = new CliCommandExecutionContext(
                this,
                jsonOutput,
                fileFormatManager,
                registry,
                pluginInventory,
                pluginPath,
                cancellationToken);
            try
            {
                CliCommandExecutionContextScope.Current = context;
                var exitCode = await ExecuteContributionCommandAsync(
                    ConsoleRedirectLock,
                    stdout,
                    stderr,
                    jsonOptions,
                    pluginCommand,
                    pluginArgs,
                    jsonOutput,
                    cancellationToken);
                return new CliRunResult { Handled = true, ExitCode = exitCode };
            }
            finally
            {
                CliCommandExecutionContextScope.Current = null;
            }
        }

        if (requiredCommandPath is null &&
            routedTokens.TakeWhile(token => token != "--").Any(IsHelpToken))
        {
            await stderr.WriteLineAsync(
                $"Help is unavailable for '{routedTokens[0]}'. Check the command name and whether its plugin is enabled.");
            return new CliRunResult { Handled = true, ExitCode = CliExitCodes.InvalidArguments };
        }

        return new CliRunResult { Handled = false, ExitCode = CliExitCodes.Success };
    }

    internal static string? TryDiscoverPlugins(Action discover)
    {
        try
        {
            discover();
            return null;
        }
        catch (Exception exception) when (GetPluginDiscoveryDatabaseBusyMessage(exception) is not null)
        {
            return GetPluginDiscoveryDatabaseBusyMessage(exception);
        }
    }

    internal static string? GetPluginDiscoveryDatabaseBusyMessage(Exception exception)
    {
        const string message = "Plugin discovery could not access the SkyCD profile database because another process has it locked. Close other SkyCD processes or retry after they finish.";

        return exception switch
        {
            CouchbaseSQLiteException { BaseError: SQLiteStatus.Busy or SQLiteStatus.Locked } => message,
            CouchbaseLiteException { Error: CouchbaseLiteError.Busy } => message,
            _ => null
        };
    }

    internal static string? TryReadPluginPathFromAppSettings()
    {
        using var cliServiceProvider = CreateCliExecutionServiceProvider();
        return TryReadPluginPathFromAppSettings(cliServiceProvider);
    }

    internal static string? TryReadPluginPathFromAppSettings(IResolverContext resolver)
    {
        return ResolveInstalledPluginPath(AppContext.BaseDirectory);
    }

    internal static string IncludeLegacyMarketplaceFolder(string? configuredPath, string legacyPluginRoot)
    {
        var paths = (configuredPath ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Path.GetFullPath)
            .ToList();
        var legacyPath = Path.GetFullPath(legacyPluginRoot);
        if (Directory.Exists(legacyPath) && !paths.Contains(legacyPath, StringComparer.OrdinalIgnoreCase))
        {
            paths.Add(legacyPath);
        }

        return string.Join(Path.PathSeparator, paths);
    }

    private static IContainer CreateCliExecutionServiceProvider()
    {
        return ServiceProvider.RegisterChildContainer(static registrator =>
        {
            new CliRuntimeServiceRegistrator().RegisterServices(registrator);
        });
    }

    private async Task<CliExitCodes> ExecuteSystemCommandAsync(
        IReadOnlyList<string> args,
        bool jsonOutput,
        FileFormatManager fileFormatManager,
        CliContributionRegistry registry,
        IReadOnlyList<CliPluginInventoryEntry> pluginInventory,
        string? pluginDirectory,
        CancellationToken cancellationToken)
    {
        var runnerArgs = NormalizeSystemRunnerArgs(args);
        var context = new CliCommandExecutionContext(
            this,
            jsonOutput,
            fileFormatManager,
            registry,
            pluginInventory,
            pluginDirectory,
            cancellationToken);

        try
        {
            CliCommandExecutionContextScope.Current = context;
            var systemContribution = new RegisteredCliContribution(
                OwnerId: "skycd-host",
                CommandPath: "skycd",
                CommandInstance: new RootCommand());
            return await ExecuteContributionCommandAsync(
                ConsoleRedirectLock,
                stdout,
                stderr,
                jsonOptions,
                systemContribution,
                runnerArgs,
                jsonOutput,
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await stderr.WriteLineAsync("Operation cancelled.");
            return CliExitCodes.Cancelled;
        }
        catch (Exception exception)
        {
            await stderr.WriteLineAsync($"Command failed: {exception.Message}");
            return CliExitCodes.CommandFailed;
        }
        finally
        {
            CliCommandExecutionContextScope.Current = null;
        }
    }

    private static string[] NormalizeSystemRunnerArgs(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
        {
            return [];
        }

        var normalized = new string[args.Count];
        for (var index = 0; index < args.Count; index++)
        {
            normalized[index] = IsSlashHelpToken(args[index])
                ? "--help"
                : args[index];
        }

        return normalized;
    }

    private static bool ShouldHandleWithSystemRunner(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
        {
            return false;
        }

        var first = args[0];
        return SystemCommandNamespaces.Any(command =>
                   command.BasePath.Equals(first, StringComparison.OrdinalIgnoreCase))
               || IsHelpToken(first)
               || IsVersionToken(first);
    }

    internal static IReadOnlySet<string> GetSystemCommandPaths()
    {
        return SystemCommandPathSet;
    }

    private static bool CanRunWithoutPluginRuntime(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
        {
            return true;
        }

        if (args.Any(IsHelpToken))
        {
            return true;
        }

        if (args.Any(IsVersionToken))
        {
            return true;
        }

        if (args.Count == 1)
        {
            return SystemCommandNamespaces.Any(systemNamespace =>
                systemNamespace.Subcommands is { Length: > 0 }
                && systemNamespace.BasePath.Equals(args[0], StringComparison.OrdinalIgnoreCase));
        }

        return false;
    }

    private static IReadOnlyList<ICliPluginCapability> GetSystemCapabilities()
    {
        return [new OpenCommand(), new ConvertCommand(), new FileFormatsCommand(), new PluginsCommand()];
    }

    private static bool TryGetConcatenatedSubcommandHint(
        IReadOnlyList<string> args,
        out string invalidCommand,
        out string suggestedCommand)
    {
        invalidCommand = string.Empty;
        suggestedCommand = string.Empty;

        if (args.Count == 0)
        {
            return false;
        }

        var first = args[0];
        if (first.Equals("list-formats", StringComparison.OrdinalIgnoreCase))
        {
            invalidCommand = first;
            suggestedCommand = "fileformats list";
            return true;
        }

        if (args.Count != 1)
        {
            return false;
        }

        var candidate = first;
        foreach (var systemNamespace in SystemCommandNamespaces.Where(static ns => ns.Subcommands is { Length: > 0 }))
        {
            foreach (var subcommand in systemNamespace.Subcommands!)
            {
                var concatenated = $"{systemNamespace.BasePath}{subcommand}";
                if (!candidate.Equals(concatenated, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                invalidCommand = candidate;
                suggestedCommand = $"{systemNamespace.BasePath} {subcommand}";
                return true;
            }
        }

        return false;
    }

    private static IReadOnlyList<string> NormalizeImplicitNamespaceHelp(IReadOnlyList<string> args)
    {
        if (args.Count != 1)
        {
            return args;
        }

        var commandNamespace = SystemCommandNamespaces.FirstOrDefault(systemNamespace =>
            systemNamespace.Subcommands is { Length: > 0 }
            && systemNamespace.BasePath.Equals(args[0], StringComparison.OrdinalIgnoreCase));
        if (commandNamespace is null)
        {
            return args;
        }

        return [args[0], "--help"];
    }

    private static (bool JsonOutput, IReadOnlyList<string> Tokens) ExtractJsonFlag(IReadOnlyList<string> args)
    {
        var json = false;
        var optionsEnded = false;
        var tokens = new List<string>(args.Count);

        foreach (var token in args)
        {
            if (token == "--")
            {
                optionsEnded = true;
            }

            if (!optionsEnded && token.Equals("--json", StringComparison.OrdinalIgnoreCase))
            {
                json = true;
                continue;
            }

            tokens.Add(token);
        }

        return (json, tokens);
    }

    private static IReadOnlyList<string> ExpandCompositeCommandToken(IReadOnlyList<string> args)
    {
        if (args.Count != 1 || !args[0].Contains(' ', StringComparison.Ordinal))
        {
            return args;
        }

        return args[0]
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToArray();
    }

    private static bool IsHelpToken(string token)
    {
        return token.Equals("--help", StringComparison.OrdinalIgnoreCase)
               || token.Equals("-h", StringComparison.OrdinalIgnoreCase)
               || IsSlashHelpToken(token);
    }

    private static bool IsSlashHelpToken(string token) =>
        token == "/?" || token.Equals("/h", StringComparison.OrdinalIgnoreCase);

    private static bool IsVersionToken(string token)
    {
        return token.Equals("--version", StringComparison.OrdinalIgnoreCase)
               || token.Equals("-v", StringComparison.OrdinalIgnoreCase);
    }

    private static SystemCommandNamespace[] DiscoverSystemCommandNamespaces()
    {
        var rootCommandType = typeof(RootCommand);
        var discoveredNamespaces = new List<SystemCommandNamespace>();

        foreach (var subcommandType in GetSubcommandTypes(rootCommandType))
        {
            var basePath = GetDeclaredCommandName(subcommandType);
            if (string.IsNullOrWhiteSpace(basePath))
            {
                continue;
            }

            var subcommands = GetSubcommandTypes(subcommandType)
                .Select(GetDeclaredCommandName)
                .Where(static name => !string.IsNullOrWhiteSpace(name))
                .ToArray()!;

            discoveredNamespaces.Add(new SystemCommandNamespace(
                basePath,
                Subcommands: subcommands.Length == 0 ? null : subcommands));
        }

        return discoveredNamespaces
            .OrderBy(static systemNamespace => systemNamespace.BasePath, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static IEnumerable<Type> GetSubcommandTypes(Type commandType)
    {
        return commandType
            .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(static property => property.GetCustomAttribute<SubcommandAttribute>() is not null)
            .Select(static property => property.PropertyType);
    }

    private static string GetDeclaredCommandName(Type commandType)
    {
        var attributeData = commandType.CustomAttributes.FirstOrDefault(attribute =>
            attribute.AttributeType == typeof(CommandAttribute));
        if (attributeData is null)
        {
            return string.Empty;
        }

        if (attributeData.ConstructorArguments.Count > 0
            && attributeData.ConstructorArguments[0].ArgumentType == typeof(string)
            && attributeData.ConstructorArguments[0].Value is string ctorValue
            && !string.IsNullOrWhiteSpace(ctorValue))
        {
            return ctorValue.Trim();
        }

        var commandAttribute = commandType.GetCustomAttribute<CommandAttribute>();
        var namedName = commandAttribute?.Name;
        return string.IsNullOrWhiteSpace(namedName) ? string.Empty : namedName.Trim();
    }

    private static string[] BuildSystemCommandPaths()
    {
        var commandPaths = new List<string>();

        foreach (var systemNamespace in SystemCommandNamespaces)
        {
            commandPaths.Add(systemNamespace.BasePath);

            if (systemNamespace.Subcommands is not { Length: > 0 })
            {
                continue;
            }

            commandPaths.AddRange(systemNamespace.Subcommands!.Select(subcommand =>
                $"{systemNamespace.BasePath} {subcommand}"));
        }

        return commandPaths.ToArray();
    }

    private static string GetVersionText()
    {
        var version = typeof(CliHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                          ?.InformationalVersion
                      ?? typeof(CliHost).Assembly.GetName().Version?.ToString()
                      ?? "unknown";
        return $"SkyCD {version}";
    }

    internal static string? ResolveInstalledPluginPath(string baseDirectory)
    {
        var applicationDirectory = new DirectoryInfo(baseDirectory);
        var deployed = Path.Combine(applicationDirectory.FullName, "Plugins");
        if (Directory.Exists(deployed))
        {
            return deployed;
        }

        string? nearest = null;
        for (var current = applicationDirectory.Parent; current is not null; current = current.Parent)
        {
            var candidate = Path.Combine(current.FullName, "Plugins");
            if (!Directory.Exists(candidate))
            {
                continue;
            }

            // In a source build, the solution's Plugins directory contains the project outputs.
            // A closer source folder such as src/SkyCD.App/Plugins only holds app code.
            if (File.Exists(Path.Combine(current.FullName, "SkyCD.slnx")))
            {
                return candidate;
            }

            nearest ??= candidate;
        }

        return nearest;
    }

    private static async Task<CliExitCodes> ExecuteContributionCommandAsync(
        Lock consoleRedirectLock,
        TextWriter stdout,
        TextWriter stderr,
        JsonSerializerOptions jsonOptions,
        RegisteredCliContribution command,
        IReadOnlyList<string> pluginArgs,
        bool jsonOutput,
        CancellationToken cancellationToken)
    {
        var commandOutput = jsonOutput ? new CommandOutputWriter(stdout) : null;
        var trackingStderr = new TrackingTextWriter(stderr);
        var executionResult = await ExecuteWithTimeoutAsync(
            token => InvokeContributionCommandAsync(
                consoleRedirectLock, commandOutput ?? stdout, trackingStderr, command, pluginArgs, jsonOutput, token),
            cancellationToken);

        if (!executionResult.Success)
        {
            if (executionResult.Error is not null)
            {
                await stderr.WriteLineAsync(executionResult.Error);
            }
            else if (!trackingStderr.HasWritten)
            {
                await stderr.WriteLineAsync($"Plugin command returned {executionResult.ExitCode}.");
            }

            return executionResult.ExitCode;
        }

        if (commandOutput is { HasWritten: false })
        {
            await stdout.WriteJsonAsync(new
            {
                success = true,
                command = command.CommandPath
            }, jsonOptions);
        }

        return executionResult.ExitCode;
    }

    private static async Task<ContributionCommandExecutionResult> InvokeContributionCommandAsync(
        Lock consoleRedirectLock,
        TextWriter stdout,
        TextWriter stderr,
        RegisteredCliContribution command,
        IReadOnlyList<string> pluginArgs,
        bool jsonOutput,
        CancellationToken cancellationToken)
    {
        try
        {
            ApplyJsonOutput(command.CommandInstance, jsonOutput);
            var runner = CreateContributionRunner(command.CommandInstance);

            var canonicalPluginArgs = CanonicalizeCommandTokens(command.CommandInstance.GetType(), pluginArgs);
            var normalizedArgs = NormalizeSystemRunnerArgs(canonicalPluginArgs);
            var exitCode = await Task.Run(() =>
            {
                lock (consoleRedirectLock)
                {
                    var previousOut = System.Console.Out;
                    var previousError = System.Console.Error;
                    try
                    {
                        System.Console.SetOut(TextWriter.Synchronized(stdout));
                        System.Console.SetError(TextWriter.Synchronized(stderr));
                        return runner.Run(normalizedArgs);
                    }
                    finally
                    {
                        System.Console.SetOut(previousOut);
                        System.Console.SetError(previousError);
                    }
                }
            }, cancellationToken);

            var mappedExitCode = System.Enum.IsDefined(typeof(CliExitCodes), exitCode)
                ? (CliExitCodes)exitCode
                : CliExitCodes.InvalidArguments;
            if (mappedExitCode != CliExitCodes.Success)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            return mappedExitCode == CliExitCodes.Success
                ? new ContributionCommandExecutionResult(true, null, mappedExitCode)
                : new ContributionCommandExecutionResult(false, null, mappedExitCode);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is OperationCanceledException &&
                                                          cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(exception.InnerException.Message, exception, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TargetInvocationException exception)
        {
            return new ContributionCommandExecutionResult(false,
                exception.InnerException?.Message ?? exception.Message, CliExitCodes.CommandFailed);
        }
        catch (Exception exception)
        {
            return new ContributionCommandExecutionResult(false, exception.Message, CliExitCodes.CommandFailed);
        }
    }

    private static async Task<ContributionCommandExecutionResult> ExecuteWithTimeoutAsync(
        Func<CancellationToken, Task<ContributionCommandExecutionResult>> executor,
        CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));

        try
        {
            return await executor(timeoutCts.Token);
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
        {
            return new ContributionCommandExecutionResult(false, exception.Message, CliExitCodes.Cancelled);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            return new ContributionCommandExecutionResult(false, "Plugin CLI handler timed out after 5 seconds.",
                CliExitCodes.CommandFailed);
        }
        catch (Exception exception)
        {
            return new ContributionCommandExecutionResult(false, exception.Message, CliExitCodes.CommandFailed);
        }
    }

    private static IReadOnlyList<string> CanonicalizeCommandTokens(Type rootCommandType, IReadOnlyList<string> args)
    {
        if (args.Count == 0)
        {
            return args;
        }

        var canonical = args.ToArray();
        var currentType = rootCommandType;

        for (var index = 0; index < canonical.Length; index++)
        {
            var token = canonical[index];
            if (token.StartsWith("-", StringComparison.Ordinal))
            {
                break;
            }

            var subcommands = GetSubcommandTypes(currentType)
                .Select(subcommandType => new
                {
                    Name = GetDeclaredCommandName(subcommandType),
                    Type = subcommandType
                })
                .Where(static item => !string.IsNullOrWhiteSpace(item.Name))
                .ToList();

            if (subcommands.Count == 0)
            {
                break;
            }

            var match = subcommands.FirstOrDefault(item =>
                item.Name.Equals(token, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                break;
            }

            canonical[index] = match.Name;
            currentType = match.Type;
        }

        return canonical;
    }

    internal static AppRunner CreateContributionRunner(object commandInstance) =>
        new AppRunner(commandInstance.GetType(), new AppSettings(), new Resources())
            .UseDependencyResolver(new CliContributionDependencyResolver(commandInstance));

    internal static void ApplyJsonOutput(object commandInstance, bool jsonOutput)
    {
        if (jsonOutput && commandInstance is ISupportsJsonOutput jsonCapable)
        {
            jsonCapable.JsonOutput = true;
        }
    }

    private sealed record ContributionCommandExecutionResult(
        bool Success,
        string? Error,
        CliExitCodes ExitCode);

    private sealed class TrackingTextWriter(TextWriter inner) : TextWriter
    {
        public bool HasWritten { get; private set; }

        public override Encoding Encoding => inner.Encoding;

        public override void Write(string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                HasWritten = true;
            }

            inner.Write(value);
        }

        public override void Write(char value)
        {
            HasWritten = true;
            inner.Write(value);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            if (count > 0)
            {
                HasWritten = true;
            }

            inner.Write(buffer, index, count);
        }

        public override void WriteLine(string? value)
        {
            HasWritten = true;
            inner.WriteLine(value);
        }

        public override void WriteLine(char value)
        {
            HasWritten = true;
            inner.WriteLine(value);
        }

        public override void WriteLine(char[] buffer, int index, int count)
        {
            HasWritten = true;
            inner.WriteLine(buffer, index, count);
        }

        public override Task WriteAsync(string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                HasWritten = true;
            }

            return inner.WriteAsync(value);
        }

        public override Task WriteAsync(char value)
        {
            HasWritten = true;
            return inner.WriteAsync(value);
        }

        public override Task WriteAsync(char[] buffer, int index, int count)
        {
            if (count > 0)
            {
                HasWritten = true;
            }

            return inner.WriteAsync(buffer, index, count);
        }

        public override Task WriteLineAsync(string? value)
        {
            HasWritten = true;
            return inner.WriteLineAsync(value);
        }

        public override Task WriteLineAsync(char value)
        {
            HasWritten = true;
            return inner.WriteLineAsync(value);
        }

        public override Task WriteLineAsync(char[] buffer, int index, int count)
        {
            HasWritten = true;
            return inner.WriteLineAsync(buffer, index, count);
        }

        public override void Flush() => inner.Flush();

        public override Task FlushAsync() => inner.FlushAsync();
    }
}

