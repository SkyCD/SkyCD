using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using CommandDotNet;
using SkyCD.Cli.Enum;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Cli.Automation;

public sealed class CliCommandService : ICliCommandService
{
    private static readonly IReadOnlyDictionary<string, Type> BuiltInCommandTypeMap = CliHost.GetSystemCommandTypes()
        .ToDictionary(command => command.Path, command => command.Type, StringComparer.OrdinalIgnoreCase);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };
    private readonly PluginManager? pluginManager;

    public CliCommandService(PluginManager? pluginManager = null)
    {
        this.pluginManager = pluginManager;
    }

    public IReadOnlyList<CliCommandDescriptor> AvailableCommands => DiscoverCommands()
        .OrderBy(command => command.Key, StringComparer.OrdinalIgnoreCase)
        .Select(command => BuildDescriptor(command.Key, command.Value))
        .ToArray();

    public async Task<CliCommandResult> ExecuteAsync(
        string commandPath,
        IReadOnlyDictionary<string, JsonNode?>? arguments = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!DiscoverCommands().TryGetValue(commandPath, out var commandType))
        {
            return UnknownCommand(commandPath);
        }

        if (CliHost.HasSubcommands(commandType) && arguments?.ContainsKey("args") == true)
        {
            return new CliCommandResult(false, (int)CliExitCodes.InvalidArguments, null,
                "Invoke a subcommand by its full command path.");
        }

        var args = BuildCliArgs(commandPath, commandType, arguments);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var host = pluginManager is null ? new CliHost(stdout, stderr) : new CliHost(stdout, stderr, pluginManager);
        var result = BuiltInCommandTypeMap.ContainsKey(commandPath)
            ? await host.TryRunAsync(args, cancellationToken)
            : await host.TryRunRegisteredCommandAsync(commandPath, args, cancellationToken);
        if (!result.Handled)
        {
            return UnknownCommand(commandPath);
        }

        var errorText = stderr.ToString().Trim();
        if (result.ExitCode != CliExitCodes.Success)
        {
            return new CliCommandResult(
                Success: false,
                ExitCode: (int)result.ExitCode,
                Data: null,
                Error: string.IsNullOrWhiteSpace(errorText) ? "Command failed." : errorText)
            {
                ClientError = GetCatalogValidationMessage(commandPath, result.ExitCode, errorText)
            };
        }

        var outputText = stdout.ToString();
        var data = NormalizeToolOutput(commandPath, outputText);
        return new CliCommandResult(
            Success: true,
            ExitCode: (int)result.ExitCode,
            Data: data,
            Error: null);
    }

    private static string? GetCatalogValidationMessage(string commandPath, CliExitCodes exitCode, string errorText)
    {
        if (exitCode != CliExitCodes.InvalidArguments)
        {
            return null;
        }

        var firstErrorLine = errorText.Split('\n', 2)[0].TrimEnd('\r');
        return (commandPath.ToLowerInvariant(), firstErrorLine) switch
        {
            ("open", "Missing required argument: <file>") => "Provide the required file argument.",
            ("open", { } error) when error.StartsWith("File not found:", StringComparison.Ordinal) =>
                "The specified catalog file does not exist.",
            ("convert", "Missing required options: --in <file> --out <file>") =>
                "Provide both the in and out options.",
            ("convert", { } error) when error.StartsWith("Input file not found:", StringComparison.Ordinal) =>
                "The specified input catalog file does not exist.",
            _ => null
        };
    }

    private static CliCommandResult UnknownCommand(string commandPath) =>
        new(Success: false, ExitCode: (int)CliExitCodes.InvalidArguments, Data: null,
            Error: $"Unknown command '{commandPath}'.");

    private static CliCommandDescriptor BuildDescriptor(string commandPath, Type commandType)
    {
        var schema = CreateInputSchemaFromCommandType(commandType);
        if (schema["properties"] is JsonObject properties)
        {
            if (CliHost.HasSubcommands(commandType))
            {
                properties.Remove("args");
            }
            else if (!BuiltInCommandTypeMap.ContainsKey(commandPath))
            {
                properties["args"] = CreateGenericInputSchema()["properties"]?["args"]?.DeepClone();
            }
        }

        return new CliCommandDescriptor(commandPath, schema, CreateOutputSchema(commandPath))
        {
            Description = CliText.ResolveHelp(commandType.GetCustomAttribute<CommandAttribute>()?.Description,
                CultureInfo.GetCultureInfo("en"))
        };
    }

    private static JsonObject CreateOutputSchema(string commandPath)
    {
        return commandPath.ToLowerInvariant() switch
        {
            "open" => CreateOpenOutputSchema(),
            "convert" => CreateConvertOutputSchema(),
            "fileformats list" => CreateFileFormatsListOutputSchema(),
            "plugins list" => CreatePluginsListOutputSchema(),
            _ => CreateGenericOutputSchema()
        };
    }

    private static JsonObject CreateGenericOutputSchema()
    {
        return new JsonObject
        {
            ["type"] = "object",
            ["description"] = "Normalized CLI command result.",
            ["properties"] = new JsonObject
            {
                ["success"] = new JsonObject { ["type"] = "boolean" },
                ["command"] = new JsonObject { ["type"] = "string" },
                ["data"] = new JsonObject { ["description"] = "Parsed JSON output when command returns JSON." },
                ["output"] = new JsonObject { ["type"] = "string", ["description"] = "Plain text output when JSON is not returned." },
                ["error"] = new JsonObject { ["type"] = "string" }
            }
        };
    }

    private static JsonObject CreateOpenOutputSchema()
    {
        return new JsonObject
        {
            ["type"] = "object",
            ["description"] = "Open command result.",
            ["properties"] = new JsonObject
            {
                ["success"] = new JsonObject { ["type"] = "boolean" },
                ["command"] = new JsonObject { ["type"] = "string", ["const"] = "open" },
                ["file"] = new JsonObject { ["type"] = "string" },
                ["formatId"] = new JsonObject { ["type"] = "string" },
                ["error"] = new JsonObject { ["type"] = "string" }
            }
        };
    }

    private static JsonObject CreateConvertOutputSchema()
    {
        return new JsonObject
        {
            ["type"] = "object",
            ["description"] = "Convert command result.",
            ["properties"] = new JsonObject
            {
                ["success"] = new JsonObject { ["type"] = "boolean" },
                ["command"] = new JsonObject { ["type"] = "string", ["const"] = "convert" },
                ["input"] = new JsonObject { ["type"] = "string" },
                ["output"] = new JsonObject { ["type"] = "string" },
                ["inputFormat"] = new JsonObject { ["type"] = "string" },
                ["outputFormat"] = new JsonObject { ["type"] = "string" },
                ["error"] = new JsonObject { ["type"] = "string" }
            }
        };
    }

    private static JsonObject CreateFileFormatsListOutputSchema()
    {
        return new JsonObject
        {
            ["type"] = "object",
            ["description"] = "List of supported file formats.",
            ["properties"] = new JsonObject
            {
                ["success"] = new JsonObject { ["type"] = "boolean" },
                ["command"] = new JsonObject { ["type"] = "string", ["const"] = "fileformats list" },
                ["data"] = new JsonObject
                {
                    ["type"] = "array",
                    ["description"] = "Array of format descriptors."
                },
                ["error"] = new JsonObject { ["type"] = "string" }
            }
        };
    }

    private static JsonObject CreatePluginsListOutputSchema()
    {
        return new JsonObject
        {
            ["type"] = "object",
            ["description"] = "Installed plugins and available CLI command paths.",
            ["properties"] = new JsonObject
            {
                ["plugins"] = new JsonObject { ["type"] = "array" },
                ["cliCommands"] = new JsonObject { ["type"] = "array" },
                ["pluginDirectory"] = new JsonObject { ["type"] = "string" },
                ["error"] = new JsonObject { ["type"] = "string" }
            }
        };
    }

    private static JsonObject CreateGenericInputSchema()
    {
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["args"] = new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject { ["type"] = "string" }
                }
            }
        };
    }

    private static JsonObject CreateInputSchemaFromCommandType(Type commandType)
    {
        var executeMethod = commandType
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(static method => method.GetCustomAttribute<DefaultCommandAttribute>() is not null);
        if (executeMethod is null)
        {
            return CreateGenericInputSchema();
        }

        var properties = new JsonObject();
        foreach (var parameter in executeMethod.GetParameters())
        {
            var optionAttribute = parameter.GetCustomAttribute<OptionAttribute>();
            var operandAttribute = parameter.GetCustomAttribute<OperandAttribute>();
            var inputName = optionAttribute?.LongName ?? operandAttribute?.Name ?? parameter.Name ?? "arg";
            var schema = new JsonObject
            {
                ["type"] = parameter.ParameterType == typeof(bool) ? "boolean" : "string"
            };

            if (optionAttribute is not null)
            {
                schema["cliOption"] = $"--{optionAttribute.LongName}";
            }

            if (operandAttribute is not null)
            {
                schema["operand"] = true;
            }

            properties[inputName] = schema;
        }

        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties
        };
    }

    private static string[] BuildCliArgs(string commandPath, Type commandType, IReadOnlyDictionary<string, JsonNode?>? input)
    {
        var args = commandPath.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        if (input is not null && input.TryGetValue("args", out var passthroughArgsNode)
                          && passthroughArgsNode is JsonArray passthroughArgs)
        {
            foreach (var arg in passthroughArgs)
            {
                if (arg is null)
                {
                    continue;
                }

                var value = arg.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    args.Add(value.Trim());
                }
            }

            args.Add("--json");
            return args.ToArray();
        }

        AppendTypedArguments(args, commandType, input);

        args.Add("--json");
        return args.ToArray();
    }

    private static void AppendTypedArguments(
        IList<string> args,
        Type commandType,
        IReadOnlyDictionary<string, JsonNode?>? input)
    {
        if (input is null)
        {
            return;
        }

        var executeMethod = commandType
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(static method => method.GetCustomAttribute<DefaultCommandAttribute>() is not null);
        if (executeMethod is null)
        {
            return;
        }

        foreach (var parameter in executeMethod.GetParameters())
        {
            var optionAttribute = parameter.GetCustomAttribute<OptionAttribute>();
            var operandAttribute = parameter.GetCustomAttribute<OperandAttribute>();
            var inputName = optionAttribute?.LongName ?? operandAttribute?.Name ?? parameter.Name ?? "arg";
            if (!input.TryGetValue(inputName, out var valueNode) || valueNode is null)
            {
                continue;
            }

            if (optionAttribute is not null)
            {
                if (parameter.ParameterType == typeof(bool))
                {
                    if (valueNode is JsonValue boolNode && boolNode.TryGetValue<bool>(out var boolValue) && boolValue)
                    {
                        args.Add($"--{optionAttribute.LongName}");
                    }

                    continue;
                }

                if (TryReadString(valueNode, out var optionValue))
                {
                    args.Add($"--{optionAttribute.LongName}");
                    args.Add(optionValue);
                }

                continue;
            }

            if (operandAttribute is not null && TryReadString(valueNode, out var operandValue))
            {
                args.Add(operandValue);
            }
        }
    }

    private static bool TryReadString(JsonNode node, out string value)
    {
        value = string.Empty;
        if (node is not JsonValue jsonValue)
        {
            return false;
        }

        if (!jsonValue.TryGetValue<string>(out var stringValue) || string.IsNullOrWhiteSpace(stringValue))
        {
            return false;
        }

        value = stringValue.Trim();
        return true;
    }

    private IReadOnlyDictionary<string, Type> DiscoverCommands()
    {
        var commands = BuiltInCommandTypeMap
            .Where(command => typeof(ISupportsJsonOutput).IsAssignableFrom(command.Value))
            .ToDictionary(command => command.Key, command => command.Value, StringComparer.OrdinalIgnoreCase);
        using var registry = CliHost.CreateCommandRegistry(pluginManager?.Plugins ?? Array.Empty<DiscoveredPlugin>());
        foreach (var command in registry.RegisteredCommands)
        {
            if (command.CommandInstance is ISupportsJsonOutput && !BuiltInCommandTypeMap.ContainsKey(command.CommandPath))
            {
                commands.TryAdd(command.CommandPath, command.CommandInstance.GetType());
            }
        }

        return commands;
    }

    private static JsonNode? TryParseJson(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<JsonNode>(output, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static JsonObject NormalizeToolOutput(string commandPath, string output)
    {
        var parsed = TryParseJson(output);
        if (parsed is JsonObject objectPayload)
        {
            return objectPayload;
        }

        if (parsed is not null)
        {
            return new JsonObject
            {
                ["success"] = true,
                ["command"] = commandPath,
                ["data"] = parsed
            };
        }

        var trimmed = output.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return new JsonObject
            {
                ["success"] = true,
                ["command"] = commandPath
            };
        }

        return new JsonObject
        {
            ["success"] = true,
            ["command"] = commandPath,
            ["output"] = trimmed
        };
    }
}
