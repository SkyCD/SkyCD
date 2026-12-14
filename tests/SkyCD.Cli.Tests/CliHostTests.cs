using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CommandDotNet;
using Couchbase.Lite;
using SkyCD.Plugin.Sample.CatalogFixture;
using SkyCD.Cli.Enum;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Cli;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.Core.DependencyInjection;
using SkyCD.Core.DependencyInjection.Registrators;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class CliHostTests
{
    [Theory]
    [InlineData("Couchbase.Lite.CouchbaseLiteException", "Busy")]
    [InlineData("Couchbase.Lite.CouchbaseSQLiteException", "Busy")]
    [InlineData("Couchbase.Lite.CouchbaseSQLiteException", "Locked")]
    public void TryDiscoverPlugins_ReportsActionableErrorForBusyProfileDatabase(
        string exceptionTypeName, string errorName)
    {
        var exception = CreateCouchbaseException(exceptionTypeName, errorName);

        var message = CliHost.TryDiscoverPlugins(() => throw exception);

        Assert.NotNull(message);
        Assert.Contains("profile database", message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Close other SkyCD processes or retry", message, StringComparison.Ordinal);
    }

    [Fact]
    public void TryDiscoverPlugins_DoesNotMaskUnrelatedFailures()
    {
        var exception = new InvalidOperationException("database locked");

        var thrown = Assert.Throws<InvalidOperationException>(
            () => CliHost.TryDiscoverPlugins(() => throw exception));

        Assert.Same(exception, thrown);

        var couchbaseException = CreateCouchbaseException(
            "Couchbase.Lite.CouchbaseLiteException", "NotFound");
        var couchbaseThrown = Assert.Throws<CouchbaseLiteException>(
            () => CliHost.TryDiscoverPlugins(() => throw couchbaseException));

        Assert.Same(couchbaseException, couchbaseThrown);
    }

    private static Exception CreateCouchbaseException(string exceptionTypeName, string errorName)
    {
        var exceptionType = typeof(CouchbaseLiteException).Assembly.GetType(exceptionTypeName, throwOnError: true)!;
        var constructor = exceptionType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(candidate => candidate.GetParameters() is [{ ParameterType: var parameterType }] &&
                                 (exceptionTypeName.Contains("SQLite", StringComparison.Ordinal)
                                     ? parameterType == typeof(int)
                                     : parameterType.IsEnum));
        var parameterType = constructor.GetParameters()[0].ParameterType;
        object errorValue = parameterType.IsEnum
            ? System.Enum.Parse(parameterType, errorName)
            : Convert.ChangeType(System.Enum.Parse(typeof(LiteCore.Interop.SQLiteStatus), errorName), parameterType);

        return (Exception)constructor.Invoke([errorValue]);
    }

    [Fact]
    public async Task Open_MalformedAscdUsesTheInjectedCatalog()
    {
        using var workspace = new TestWorkspace();
        var inputPath = workspace.GetPath("invalid.ascd");
        await using (var target = File.Create(inputPath))
        await using (var compressed = new DeflateStream(target, CompressionMode.Compress))
        await using (var writer = new StreamWriter(compressed))
        {
            await writer.WriteLineAsync(AscdCatalogFixture.Header);
            await writer.WriteLineAsync("{");
        }

        using var output = new StringWriter();
        using var error = new StringWriter();
        var result = await new CliHost(output, error).TryRunAsync(["open", inputPath, "--format", "legacy-ascd"]);

        Assert.Equal(CliExitCodes.CommandFailed, result.ExitCode);
        Assert.Contains("Line 2: Invalid JSON record.", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Convert_MissingInputFile_WritesInputPathToStderrAndReturnsNonzeroExitCode()
    {
        using var workspace = new TestWorkspace();
        var missingPath = workspace.GetPath("does-not-exist.ascd");
        var outputPath = workspace.GetPath("catalog.csv");
        using var output = new StringWriter();
        using var error = new StringWriter();
        var result = await new CliHost(output, error).TryRunAsync(
            ["convert", "--in", missingPath, "--out", outputPath]);

        Assert.True(result.Handled);
        Assert.NotEqual(CliExitCodes.Success, result.ExitCode);
        Assert.Contains(missingPath, error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Plugin command returned", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("open")]
    [InlineData("convert")]
    public async Task CatalogCommand_WritesExactlyOneJsonDocumentToStream(string command)
    {
        using var workspace = new TestWorkspace();
        var inputPath = Path.Combine(workspace.Root, "catalog.ascd");
        var outputPath = Path.Combine(workspace.Root, "catalog.csv");
        await WriteAscdFixtureAsync(inputPath, """
            { "schemaVersion": "skycd.catalog.v1", "payload": [] }
            """);
        using var stream = new MemoryStream();
        using var output = new StreamWriter(stream) { AutoFlush = true };
        using var error = new StringWriter();
        var host = new CliHost(output, error);
        string[] args = command == "open"
            ? ["open", inputPath, "--format", "legacy-ascd", "--json"]
            : ["convert", "--in", inputPath, "--out", outputPath, "--in-format", "legacy-ascd",
                "--format", "skycd-csv", "--json"];

        var result = await host.TryRunAsync(args);

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.Empty(error.ToString());
        using var document = JsonDocument.Parse(stream.ToArray());
        var root = document.RootElement;
        Assert.True(root.GetProperty("success").GetBoolean());
        Assert.Equal(command, root.GetProperty("command").GetString());
        Assert.Equal(inputPath, root.GetProperty(command == "open" ? "file" : "inputPath").GetString());
        if (command == "open")
        {
            Assert.Equal("legacy-ascd", root.GetProperty("formatId").GetString());
        }
        else
        {
            Assert.Equal(outputPath, root.GetProperty("outputPath").GetString());
            Assert.Equal("skycd-csv", root.GetProperty("outputFormatId").GetString());
        }
    }

    [Fact]
    public async Task RootHelp_ShowsConciseCommandList()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(
            output,
            error);

        var result = await host.TryRunAsync(["--help"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        var text = output.ToString();
        Assert.Contains("Usage:", text, StringComparison.Ordinal);
        Assert.Contains("[command]", text, StringComparison.Ordinal);
        Assert.Contains("open", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("convert", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("fileformats", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("plugins", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public async Task RootHelp_WithWindowsSwitch_ShowsConciseCommandList()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(
            output,
            error);

        var result = await host.TryRunAsync(["/?"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        var text = output.ToString();
        Assert.Contains("Usage:", text, StringComparison.Ordinal);
        Assert.Contains("[command]", text, StringComparison.Ordinal);
        Assert.Contains("open", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("plugins", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public void TryReadPluginPathFromAppSettings_ReturnsInstalledDefaultPath()
    {
        var resolved = CliHost.TryReadPluginPathFromAppSettings();
        Assert.NotNull(resolved);
        Assert.EndsWith("Plugins", resolved, StringComparison.OrdinalIgnoreCase);
        Assert.True(Directory.Exists(resolved));
    }

    [Fact]
    public void TryReadPluginPathFromAppSettings_IgnoresEnvironmentVariable()
    {
        var previousValue = Environment.GetEnvironmentVariable("SKYCD_PLUGIN_PATH");
        using var workspace = new TestWorkspace();

        try
        {
            var envPath = workspace.GetPath("EnvPlugins");
            Environment.SetEnvironmentVariable("SKYCD_PLUGIN_PATH", envPath);
            var resolved = CliHost.TryReadPluginPathFromAppSettings();

            Assert.NotNull(resolved);
            Assert.EndsWith("Plugins", resolved, StringComparison.OrdinalIgnoreCase);
            Assert.True(Directory.Exists(resolved));
            Assert.NotEqual(Path.GetFullPath(envPath), resolved);
        }
        finally
        {
            Environment.SetEnvironmentVariable("SKYCD_PLUGIN_PATH", previousValue);
        }
    }

    [Fact]
    public async Task OpenHelp_ShowsCommandSpecificOptions()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(
            output,
            error);

        var result = await host.TryRunAsync(["open", "--help"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        var text = output.ToString();
        Assert.Contains("Usage:", text, StringComparison.Ordinal);
        Assert.Contains("open <file> [--format <id>] [--json]", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--format", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public async Task ConvertHelp_ShowsCommandSpecificOptions()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(
            output,
            error);

        var result = await host.TryRunAsync(["convert", "--help"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        var text = output.ToString();
        Assert.Contains("convert --in <file> --out <file>", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[--json]", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--in", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--out", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--in-format", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--overwrite", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Theory]
    [InlineData("plugins")]
    [InlineData("fileformats")]
    public async Task ListHelp_ShowsJsonFlag(string group)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);

        var result = await host.TryRunAsync([group, "list", "--help"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.Contains($"{group} list [--json]", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(error.ToString());
    }

    [Fact]
    public async Task PluginsHelp_ShowsListSubcommand()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(
            output,
            error);

        var result = await host.TryRunAsync(["plugins", "--help"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        var text = output.ToString();
        Assert.Contains("plugins [command]", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("list", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public async Task PluginsHelp_WithWindowsSwitch_ShowsListSubcommand()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(
            output,
            error);

        var result = await host.TryRunAsync(["plugins", "/?"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        var text = output.ToString();
        Assert.Contains("plugins [command]", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("list", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public async Task FileFormatsHelp_ShowsListSubcommand()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(
            output,
            error);

        var result = await host.TryRunAsync(["fileformats", "--help"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        var text = output.ToString();
        Assert.Contains("fileformats [command]", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("list", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public async Task RootHelp_UsesCommandDotNetUsageFormat()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(output, error);

        var result = await host.TryRunAsync(["--help"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        var text = output.ToString();
        Assert.Contains("Usage:", text, StringComparison.Ordinal);
        Assert.Contains("[command]", text, StringComparison.Ordinal);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public async Task Plugins_WithoutSubcommand_ShowsPluginsHelp()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(
            output,
            error);

        var result = await host.TryRunAsync(["plugins"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        var text = output.ToString();
        Assert.Contains("plugins [command]", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("list", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public async Task FileFormats_WithoutSubcommand_ShowsFileFormatsHelp()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(
            output,
            error);

        var result = await host.TryRunAsync(["fileformats"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        var text = output.ToString();
        Assert.Contains("fileformats [command]", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("list", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public async Task Plugins_WithoutSubcommand_WithJson_ShowsHelp()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(
            output,
            error);

        var result = await host.TryRunAsync(["plugins", "--json"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.Contains("plugins [command]", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public async Task FileFormats_WithoutSubcommand_WithJson_ShowsHelp()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(
            output,
            error);

        var result = await host.TryRunAsync(["fileformats", "--json"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.Contains("fileformats [command]", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public async Task ListFormatsAlias_IsRejectedWithHint()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(output, error);

        var result = await host.TryRunAsync(["list-formats"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.InvalidArguments, result.ExitCode);
        Assert.Contains("Unknown command 'list-formats'. Did you mean 'fileformats list'?", error.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListFormatsAlias_Help_IsRejectedWithHint()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(
            output,
            error);

        var result = await host.TryRunAsync(["list-formats", "--help"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.InvalidArguments, result.ExitCode);
        Assert.Contains("Unknown command 'list-formats'. Did you mean 'fileformats list'?", error.ToString(),
            StringComparison.Ordinal);
    }


    [Fact]
    public async Task UnavailablePluginHelp_ReturnsInvalidArguments()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);

        var result = await host.TryRunAsync(["unregistered-plugin", "subcommand", "--help"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.InvalidArguments, result.ExitCode);
        Assert.Contains("Help is unavailable for 'unregistered-plugin'.", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task HelpLikeOperandAfterDelimiter_RemainsUnhandled()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);

        var result = await host.TryRunAsync(["unregistered-plugin", "--", "--help"]);

        Assert.False(result.Handled);
        Assert.Empty(error.ToString());
    }

    [Fact]
    public async Task PluginsList_AsConcatenatedToken_ReturnsInvalidArgumentsWithHint()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(output, error);

        var result = await host.TryRunAsync(["pluginslist"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.InvalidArguments, result.ExitCode);
        Assert.Contains("Unknown command 'pluginslist'. Did you mean 'plugins list'?", error.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task FileFormatsList_AsConcatenatedToken_ReturnsInvalidArgumentsWithHint()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(output, error);

        var result = await host.TryRunAsync(["fileformatslist"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.InvalidArguments, result.ExitCode);
        Assert.Contains("Unknown command 'fileformatslist'. Did you mean 'fileformats list'?", error.ToString(),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Missing required argument: <file>", "open")]
    [InlineData("Missing required options: --in <file> --out <file>", "convert", "--in", "valid.xml")]
    public async Task ContributionCommand_MissingRequiredInput_ReturnsInvalidArguments(
        string expectedError, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(output, error);

        var result = await host.TryRunAsync(args);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.InvalidArguments, result.ExitCode);
        Assert.Contains(expectedError, error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Open_RejectsJsonCatalogsEvenWhenFormatIsExplicit(bool explicitFormat)
    {
        using var workspace = new TestWorkspace();
        var inputPath = workspace.GetPath("catalog.json");
        await File.WriteAllTextAsync(inputPath, """{"schemaVersion":"skycd.catalog.v1","payload":[]}""");
        using var output = new StringWriter();
        using var error = new StringWriter();
        var args = explicitFormat ? new[] { "open", inputPath, "--format", "skycd-json" } : ["open", inputPath];

        var result = await new CliHost(output, error).TryRunAsync(args);

        Assert.True(result.Handled);
        Assert.NotEqual(CliExitCodes.Success, result.ExitCode);
        Assert.DoesNotContain("Opened", output.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Open_PreservesLiteralJsonOperandAfterOptionsEnd(bool jsonOutput)
    {
        using var workspace = new TestWorkspace();
        const string fileName = "--json";
        var file = Path.Combine(workspace.Root, fileName);
        await WriteAscdFixtureAsync(file);

        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);
        string[] args = jsonOutput
            ? ["open", "--format", "legacy-ascd", "--json", "--", fileName]
            : ["open", "--format", "legacy-ascd", "--", fileName];

        var originalDirectory = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(workspace.Root);
            // The working directory can resolve a symlink in the workspace path, such as /var on macOS.
            var expectedPath = Path.GetFullPath(fileName);
            var result = await host.TryRunAsync(args);

            Assert.True(result.Handled);
            Assert.Equal(CliExitCodes.Success, result.ExitCode);
            Assert.Empty(error.ToString());

            if (jsonOutput)
            {
                using var document = JsonDocument.Parse(output.ToString());
                Assert.Equal(expectedPath, document.RootElement.GetProperty("file").GetString());
            }
            else
            {
                Assert.StartsWith($"Opened '{expectedPath}'", output.ToString(), StringComparison.Ordinal);
            }
        }
        finally
        {
            Directory.SetCurrentDirectory(originalDirectory);
        }
    }

    [Fact]
    public async Task Convert_OnlyReplacesAnExistingOutputWithOverwritePermission()
    {
        using var workspace = new TestWorkspace();
        var inputPath = workspace.GetPath("catalog.ascd");
        var outputPath = workspace.GetPath("catalog.csv");
        await WriteAscdFixtureAsync(inputPath, """{"schemaVersion":"skycd.catalog.v1","payload":[]}""");
        await File.WriteAllTextAsync(outputPath, "existing output");
        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);
        string[] command = ["convert", "--in", inputPath, "--out", outputPath, "--in-format", "legacy-ascd", "--format", "skycd-csv"];

        var protectedResult = await host.TryRunAsync(command);

        Assert.Equal(CliExitCodes.InvalidArguments, protectedResult.ExitCode);
        Assert.Contains("--overwrite", error.ToString(), StringComparison.Ordinal);
        Assert.Equal("existing output", await File.ReadAllTextAsync(outputPath));

        var overwriteResult = await host.TryRunAsync([.. command, "--overwrite"]);

        Assert.Equal(CliExitCodes.Success, overwriteResult.ExitCode);
        Assert.Contains("NodeId,ParentId,Kind,Name,SizeBytes", await File.ReadAllTextAsync(outputPath),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Convert_AscdToCsv_PreservesHierarchyAcrossPropertyCasings()
    {
        using var workspace = new TestWorkspace();
        var tempDirectory = workspace.Root;
        var inputPath = Path.Combine(tempDirectory, "catalog.ascd");
        var outputPath = Path.Combine(tempDirectory, "catalog.csv");
        await WriteAscdFixtureAsync(inputPath,
            """
            {
              "schemaVersion": "skycd.catalog.v1",
              "payload": [
                {
                  "nodeId": "library",
                  "parentId": "",
                  "kind": "Folder",
                  "name": "Library",
                  "sizeBytes": "0"
                },
                {
                  "NodeId": "track",
                  "ParentId": "library",
                  "Kind": "File",
                  "Name": "Track A.mp3",
                  "SizeBytes": 1234
                }
              ]
            }
            """,
            Encoding.UTF8);

        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(output, error);

        var result = await host.TryRunAsync([
            "convert", "--in", inputPath, "--out", outputPath, "--in-format", "legacy-ascd", "--format", "skycd-csv"
        ]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.True(File.Exists(outputPath));
        var converted = await File.ReadAllTextAsync(outputPath, Encoding.UTF8);
        Assert.Contains("NodeId,ParentId,Kind,Name,SizeBytes", converted, StringComparison.Ordinal);
        Assert.Contains("library,,folder,Library,0", converted, StringComparison.Ordinal);
        Assert.Contains("track,library,file,Track A.mp3,1234", converted, StringComparison.Ordinal);
        Assert.DoesNotContain("Command failed", error.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Convert_InferredCsvUsesCatalogFormatAndExplicitCsvListStillExports()
    {
        using var workspace = new TestWorkspace();
        var inputPath = Path.Combine(workspace.Root, "catalog.ascd");
        var csvPath = Path.Combine(workspace.Root, "catalog.csv");
        var listPath = Path.Combine(workspace.Root, "list.csv");
        await WriteAscdFixtureAsync(inputPath, """
            {"schemaVersion":"skycd.catalog.v1","payload":[{"nodeId":"1","kind":"folder","name":"Movies"}]}
            """);

        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);

        await ConvertAsync(["convert", "--in", inputPath, "--out", csvPath, "--in-format", "legacy-ascd"]);
        Assert.StartsWith("NodeId,ParentId,Kind,Name,SizeBytes", await File.ReadAllTextAsync(csvPath));

        await ConvertAsync(["convert", "--in", inputPath, "--out", listPath, "--in-format", "legacy-ascd", "--format", "skycd-csv-list"]);
        Assert.StartsWith("Name,Path,Kind,SizeBytes,Modified,Description,Disk", await File.ReadAllTextAsync(listPath));

        async Task ConvertAsync(string[] args)
        {
            var result = await host.TryRunAsync(args);
            Assert.True(result.Handled);
            Assert.True(result.ExitCode == CliExitCodes.Success, error.ToString());
        }
    }

    [Theory]
    [InlineData("skycd-toml", "catalog.toml", "[[nodes]]\nnodeId = \"track-a\"")]
    [InlineData("skycd-yaml", "catalog.yaml", "kind: file")]
    public async Task Convert_Ascd_ToStructuredExports_WritesRows(
        string formatId, string fileName, string expectedMarker)
    {
        using var workspace = new TestWorkspace();
        var inputPath = workspace.GetPath("catalog.ascd");
        var tablePath = workspace.GetPath(fileName);
        await WriteAscdFixtureAsync(inputPath, """
            {
              "schemaVersion": "skycd.catalog.v1",
              "payload": [
                { "nodeId": "track-b", "parentId": "library", "kind": "file", "name": "B.mp3", "sizeBytes": 2 },
                { "nodeId": "track-a", "parentId": "library", "kind": "file", "name": "A.mp3", "sizeBytes": 1 }
              ]
            }
            """, Encoding.UTF8);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);

        var converted = await host.TryRunAsync([
            "convert", "--in", inputPath, "--out", tablePath, "--in-format", "legacy-ascd", "--format", formatId
        ]);
        Assert.Equal(CliExitCodes.Success, converted.ExitCode);
        var tableText = await File.ReadAllTextAsync(tablePath, Encoding.UTF8);
        Assert.Contains(".mp3", tableText, StringComparison.Ordinal);
        Assert.Contains(expectedMarker, tableText, StringComparison.Ordinal);
        Assert.True(tableText.IndexOf("track-a", StringComparison.Ordinal) <
                    tableText.IndexOf("track-b", StringComparison.Ordinal),
            $"Expected node ordering by nodeId, but got:{Environment.NewLine}{tableText}");


    }

    [Fact]
    public async Task Convert_InfersLegacySourceAndExportsItsCatalogHierarchy()
    {
        using var workspace = new TestWorkspace();
        const string listing = """
            # SkyCD Text Format (SCD)
            [1MB] [Disk]\Games\Doom.exe
            """;
        var inputPath = workspace.GetPath("catalog.scd");
        var outputPath = workspace.GetPath("catalog.csv");
        await File.WriteAllTextAsync(inputPath, listing);
        using var output = new StringWriter();
        using var error = new StringWriter();

        var converted = await new CliHost(output, error).TryRunAsync([
            "convert", "--in", inputPath, "--out", outputPath
        ]);

        Assert.True(converted.ExitCode == CliExitCodes.Success, error.ToString());
        var rows = (await File.ReadAllLinesAsync(outputPath)).Skip(1).Select(line => line.Split(',')).ToArray();
        var folder = Assert.Single(rows, row => row[3] == "Games");
        var file = Assert.Single(rows, row => row[3] == "Doom.exe");
        Assert.Equal(folder[0], file[1]);
        Assert.Equal(listing, await File.ReadAllTextAsync(inputPath));
    }

    [Fact]
    public async Task Convert_AscdThroughAscd_PreservesCatalogMetadata()
    {
        using var workspace = new TestWorkspace();
        var inputPath = workspace.GetPath("catalog.ascd");
        var outputPath = workspace.GetPath("converted.ascd");
        await WriteAscdFixtureAsync(inputPath, """
            {"schemaVersion":"skycd.catalog.v1","payload":{
                "nodes":[{"id":"folder","name":"Root","type":"Folder"}],
                "tagDefinitions":[{"id":"favorite","name":"Favorite"}],
                "locationDefinitions":[{"id":"shelf","name":"Shelf"}]
            }}
            """);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);

        var converted = await host.TryRunAsync([
            "convert", "--in", inputPath, "--in-format", "legacy-ascd",
            "--out", outputPath, "--format", "legacy-ascd"
        ]);

        Assert.True(converted.ExitCode == CliExitCodes.Success, error.ToString());
        Assert.DoesNotContain("tagDefinitions", error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("locationDefinitions", error.ToString(), StringComparison.Ordinal);
        Assert.Equal(CliExitCodes.Success, (await host.TryRunAsync(["open", outputPath])).ExitCode);

        await using (var file = File.OpenRead(outputPath))
        await using (var compressed = new DeflateStream(file, CompressionMode.Decompress))
        using (var reader = new StreamReader(compressed))
        {
            Assert.Equal(AscdCatalogFixture.Header, await reader.ReadLineAsync());
        }

        var roundTripPath = workspace.GetPath("round-trip.json");
        var exported = await host.TryRunAsync(["convert", "--in", outputPath, "--out", roundTripPath]);
        Assert.True(exported.ExitCode == CliExitCodes.Success, error.ToString());
        using var roundTrip = JsonDocument.Parse(await File.ReadAllTextAsync(roundTripPath));
        var payload = roundTrip.RootElement.GetProperty("payload");
        Assert.Equal("Favorite", payload.GetProperty("tagDefinitions")[0].GetProperty("name").GetString());
        Assert.Equal("Shelf", payload.GetProperty("locationDefinitions")[0].GetProperty("name").GetString());
        Assert.Equal("Root", payload.GetProperty("nodes")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Convert_SkyCdCsvInput_IsRejected()
    {
        using var workspace = new TestWorkspace();
        var inputPath = Path.Combine(workspace.Root, "catalog.csv");
        var outputPath = Path.Combine(workspace.Root, "catalog.ascd");
        await File.WriteAllTextAsync(inputPath, """
            NodeId,ParentId,Kind,Name,SizeBytes
            1,,Folder,Root,0
            2,1,Folder,Child,0
            3,2,File,Track.mp3,1234
            """);

        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);
        var result = await host.TryRunAsync([
            "convert", "--in", inputPath, "--out", outputPath, "--in-format", "skycd-csv", "--format", "legacy-ascd"
        ]);

        Assert.True(result.Handled);
        Assert.NotEqual(CliExitCodes.Success, result.ExitCode);
        Assert.False(File.Exists(outputPath));
    }

    [Fact]
    public async Task Convert_TaggedAscdToCsv_ReportsTagDefinitions()
    {
        using var workspace = new TestWorkspace();
        var inputPath = workspace.GetPath("tagged.ascd");
        var outputPath = workspace.GetPath("tagged.csv");
        await WriteAscdFixtureAsync(inputPath, """
            {
              "schemaVersion": "skycd.catalog.v1",
              "payload": {
                "nodes": [{"nodeId":"track","parentId":"library","kind":"File","name":"Track.mp3","sizeBytes":12}],
                "tagDefinitions": [{"id":"tag-favorites","name":"Favorites"}]
              }
            }
            """);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);

        var result = await host.TryRunAsync([
            "convert", "--in", inputPath, "--out", outputPath, "--in-format", "legacy-ascd", "--format", "skycd-csv"
        ]);

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        var converted = await File.ReadAllTextAsync(outputPath);
        Assert.Contains("track,library,file,Track.mp3,12", converted, StringComparison.Ordinal);
        Assert.Contains("cannot preserve catalog scope 'tagDefinitions' (1)", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Convert_TaggedAscdToJson_PreservesTagDefinitions()
    {
        using var workspace = new TestWorkspace();
        var inputPath = workspace.GetPath("tagged-input.ascd");
        var outputPath = workspace.GetPath("tagged-output.json");
        await WriteAscdFixtureAsync(inputPath, """
            {"schemaVersion":"skycd.catalog.v1","payload":{"nodes":[],"tagDefinitions":[{"id":"tag-favorites","name":"Favorites"}]}}
            """);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);

        var result = await host.TryRunAsync([
            "convert", "--in", inputPath, "--out", outputPath, "--in-format", "legacy-ascd", "--format", "skycd-json"
        ]);

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        using var converted = JsonDocument.Parse(await File.ReadAllTextAsync(outputPath));
        Assert.Equal("tag-favorites", converted.RootElement.GetProperty("payload")
            .GetProperty("tagDefinitions")[0].GetProperty("id").GetString());
        Assert.Empty(error.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Convert_AscdToCsv_ReportsDroppedCustomProperty(bool json)
    {
        using var workspace = new TestWorkspace();
        var inputPath = Path.Combine(workspace.Root, "catalog.ascd");
        var outputPath = Path.Combine(workspace.Root, "catalog.csv");
        await WriteAscdFixtureAsync(inputPath,
            """
            {"schemaVersion":"skycd.catalog.v1","payload":[
                {"nodeId":"file","parentId":"","kind":"file","name":"File.txt","sizeBytes":42,
                 "properties":{"X-QA":"value"}}
            ]}
            """);

        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);
        var args = new List<string>
        {
            "convert", "--in", inputPath, "--out", outputPath, "--in-format", "legacy-ascd", "--format", "skycd-csv"
        };
        if (json)
        {
            args.Add("--json");
        }

        var result = await host.TryRunAsync(args.ToArray());

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.DoesNotContain("X-QA", await File.ReadAllTextAsync(outputPath), StringComparison.Ordinal);
        if (json)
        {
            using var document = JsonDocument.Parse(output.ToString());
            Assert.Contains(document.RootElement.GetProperty("dataLoss").EnumerateArray(),
                item => item.GetProperty("name").GetString()!.Contains("X-QA", StringComparison.Ordinal) &&
                        item.GetProperty("affectedCount").GetInt32() == 1);
        }
        else
        {
            Assert.Contains("Warning:", error.ToString(), StringComparison.Ordinal);
            Assert.Contains("X-QA", error.ToString(), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Convert_AscdToCsv_PreservesRowsAndReportsCatalogLoss(bool jsonOutput)
    {
        using var workspace = new TestWorkspace();
        var inputPath = Path.Combine(workspace.Root, "catalog.ascd");
        var outputPath = Path.Combine(workspace.Root, "catalog.csv");
        await WriteAscdFixtureAsync(inputPath,
            """
            {
              "schemaVersion":"skycd.catalog.v1",
              "payload":{
                "nodes":[
                  {"NodeId":"1","Kind":"folder","Name":"Å½Ä…sis","SizeBytes":0},
                  {"NodeId":"2","ParentId":"1","Kind":"file","Name":"æ—¥æœ¬èªž","SizeBytes":9007199254740993,"Properties":{"Description":"synthetic"}}
                ],
                "customFields":[{"id":"qa","name":"QA","type":"text"}],
                "virtualCollections":[{"id":"qa-set","name":"QA Set","nodeIds":["2"]}]
              }
            }
            """);

        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);

        string[] args = [
            "convert", "--in", inputPath, "--out", outputPath, "--in-format", "legacy-ascd", "--format", "skycd-csv"
        ];
        if (jsonOutput)
        {
            args = [.. args, "--json"];
        }

        var result = await host.TryRunAsync(args);

        Assert.True(result.Handled);
        Assert.True(result.ExitCode == CliExitCodes.Success, error.ToString());
        var converted = await File.ReadAllTextAsync(outputPath, Encoding.UTF8);
        Assert.Contains("1,,folder,Å½Ä…sis,0", converted, StringComparison.Ordinal);
        Assert.Contains("2,1,file,æ—¥æœ¬èªž,9007199254740993", converted, StringComparison.Ordinal);
        Assert.DoesNotContain("customFields", converted, StringComparison.Ordinal);
        Assert.DoesNotContain("virtualCollections", converted, StringComparison.Ordinal);
        if (jsonOutput)
        {
            using var document = JsonDocument.Parse(output.ToString());
            var dataLoss = document.RootElement.GetProperty("dataLoss").EnumerateArray().ToArray();
            Assert.Contains(dataLoss, item =>
                item.GetProperty("name").GetString()!.Contains("Description", StringComparison.Ordinal));
            Assert.Contains(dataLoss, item => item.GetProperty("name").GetString() == "customFields");
            Assert.Contains(dataLoss, item => item.GetProperty("name").GetString() == "virtualCollections");
        }
        else
        {
            Assert.Contains("Warning:", error.ToString(), StringComparison.Ordinal);
            Assert.Contains("Description", error.ToString(), StringComparison.Ordinal);
            Assert.Contains("customFields", error.ToString(), StringComparison.Ordinal);
            Assert.Contains("virtualCollections", error.ToString(), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RelativePathArgumentsPreserveLeadingSpaces(bool convert)
    {
        using var workspace = new TestWorkspace();
        const string inputName = " spaced.ascd";
        const string outputName = " spaced-copy.csv";
        const string trimmedOutputName = "spaced-copy.csv";
        await WriteAscdFixtureAsync(Path.Combine(workspace.Root, inputName));
        await File.WriteAllTextAsync(Path.Combine(workspace.Root, "spaced.ascd"), "invalid catalog");
        await File.WriteAllTextAsync(Path.Combine(workspace.Root, trimmedOutputName), "leave this file alone");

        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);
        string[] args = convert
            ? ["convert", "--in", inputName, "--out", outputName, "--in-format", "legacy-ascd", "--format", "skycd-csv"]
            : ["open", inputName, "--format", "legacy-ascd"];

        var originalDirectory = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(workspace.Root);
            var expectedPath = Path.GetFullPath(convert ? outputName : inputName);
            var result = await host.TryRunAsync(args);

            Assert.True(result.Handled);
            Assert.Equal(CliExitCodes.Success, result.ExitCode);
            Assert.Empty(error.ToString());
            Assert.Contains(expectedPath, output.ToString(), StringComparison.Ordinal);
            if (convert)
            {
                Assert.True(File.Exists(expectedPath));
                Assert.Equal("leave this file alone", await File.ReadAllTextAsync(trimmedOutputName));
            }
        }
        finally
        {
            Directory.SetCurrentDirectory(originalDirectory);
        }
    }

    [Fact]
    public async Task Convert_AscdToJson_WarnsWhenTheWriterDropsCatalogScope()
    {
        using var workspace = new TestWorkspace();
        var inputPath = Path.Combine(workspace.Root, "input.ascd");
        var outputPath = Path.Combine(workspace.Root, "output.json");
        const string input = """
                             {"schemaVersion":"skycd.catalog.v1","payload":[],"catalogScope":[{"category":"collections","name":"virtualCollections","affectedCount":4,"sample":"Collection 1, Collection 2, Collection 3"}]}
                             """;
        await WriteAscdFixtureAsync(inputPath, input);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(output, error);

        var result = await host.TryRunAsync(["convert", "--in", inputPath, "--out", outputPath, "--in-format", "legacy-ascd"]);

        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        using var actual = JsonDocument.Parse(await File.ReadAllTextAsync(outputPath));
        Assert.Equal("skycd.catalog.v1", actual.RootElement.GetProperty("schemaVersion").GetString());
        Assert.Equal(0, actual.RootElement.GetProperty("payload").GetArrayLength());
        Assert.False(actual.RootElement.TryGetProperty("catalogScope", out _));
        Assert.Contains("cannot preserve catalog scope 'virtualCollections' (4)", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PluginsList_ReturnsSuccess()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(output, error);

        var result = await host.TryRunAsync(["plugins", "list"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.Contains("Plugin directories checked:", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public async Task FileFormatsList_ReturnsSuccess()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new CliHost(output, error);

        var result = await host.TryRunAsync(["fileformats", "list"]);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.Contains("skycd-json", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public void FileFormatsList_WithJson_WritesOneJsonValueToStdout()
    {
        using var sandbox = new AppDataSandbox();
        using var outputStream = new MemoryStream();
        using var output = new StreamWriter(outputStream, new UTF8Encoding(false), leaveOpen: true);
        using var error = new StringWriter();
        using var consoleOutput = new StringWriter();
        using var consoleError = new StringWriter();
        var previousConsoleOutput = System.Console.Out;
        var previousConsoleError = System.Console.Error;

        CliRunResult result;
        try
        {
            System.Console.SetOut(consoleOutput);
            System.Console.SetError(consoleError);
            result = CliEntryPoint.TryRun(["fileformats", "list", "--json"], output, error);
        }
        finally
        {
            System.Console.SetOut(previousConsoleOutput);
            System.Console.SetError(previousConsoleError);
        }

        output.Flush();
        outputStream.Position = 0;
        using var json = JsonDocument.Parse(outputStream);

        Assert.True(result.Handled);
        Assert.Equal(CliExitCodes.Success, result.ExitCode);
        Assert.Equal(JsonValueKind.Array, json.RootElement.ValueKind);
        Assert.Empty(consoleOutput.ToString());
    }
    internal static async Task WriteAscdFixtureAsync(string path, string json = "[]", Encoding? encoding = null)
    {
        using var fixture = JsonDocument.Parse(json);
        var root = fixture.RootElement;
        var payload = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("payload", out var wrapped)
            ? wrapped : root;
        var metadata = new Dictionary<string, JsonElement>();
        if (payload.ValueKind == JsonValueKind.Object)
        {
            foreach (var field in payload.EnumerateObject())
            {
                if (field.Name != "nodes")
                {
                    metadata.Add(field.Name, field.Value);
                }
            }

            payload = payload.GetProperty("nodes");
        }

        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("catalogScope", out var scope))
        {
            metadata["catalogScope"] = scope;
        }

        await using var target = File.Create(path);
        await using var compressed = new DeflateStream(target, CompressionMode.Compress);
        await using var writer = new StreamWriter(compressed, encoding ?? Encoding.UTF8);
        await writer.WriteLineAsync(AscdCatalogFixture.Header);
        if (metadata.Count > 0)
        {
            await writer.WriteLineAsync("# skycd.metadata " + JsonSerializer.Serialize(metadata));
        }

        foreach (var row in payload.EnumerateArray())
        {
            await writer.WriteLineAsync(JsonSerializer.Serialize(row));
        }
    }
}
