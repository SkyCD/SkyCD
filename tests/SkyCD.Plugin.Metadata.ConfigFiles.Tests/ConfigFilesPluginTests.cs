using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.Metadata.Text;
using SkyCD.Plugin.Metadata.ConfigFiles.Exceptions;
using SkyCD.Plugin.Metadata.ConfigFiles.Models;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Capabilities.Media;
using Xunit;
using SkyCD.TestSupport;

namespace SkyCD.Plugin.Metadata.ConfigFiles.Tests;

public sealed class ConfigFilesPluginTests
{
    private const string PluginId = "SkyCD.Plugin.YamlToml";

    private const string SingleYaml = """
        # heading
        "quoted key": value
        count: 2
        """;

    private const string MultiYaml = """
        name: one
        ---
        name: two
        """;

    private const string AnchorYaml = """
        base: &base
          a: 1
        copy: *base
        merged:
          <<: *base
          b: 2
        """;

    private const string TomlSample = """
        # root
        title = "demo"

        [owner]
        name = "Ada"

        [database]
        ports = [8000, 8001]
        enabled = true
        "dotted.key" = "quoted"

        [server.connection]
        when = 2024-01-02T03:04:05Z
        note = '''
        line one
        line two
        '''

        [[products]]
        name = "widget"

        [[products]]
        name = "gadget"
        """;

    [Fact]
    public async Task Yaml_PublishesStructureForASingleDocument()
    {
        var values = await ExtractAsync(".yaml", SingleYaml);

        Assert.Equal("yaml", Text(values, ConfigFilesSchema.Format));
        Assert.True(Bool(values, ConfigFilesSchema.Valid));
        Assert.True(Integer(values, ConfigFilesSchema.MappingCount) >= 1);
        Assert.True(Integer(values, ConfigFilesSchema.ScalarCount) >= 2);
        Assert.True(Integer(values, ConfigFilesSchema.CommentCount) >= 1);
        Assert.Contains("quoted key", Text(values, ConfigFilesSchema.TopLevelKeys), StringComparison.Ordinal);
        Assert.DoesNotContain(values, value => value.Key == ConfigFilesSchema.FormatVersion);
    }

    [Fact]
    public async Task Yaml_CountsDocumentsAnchorsAliasesAndMergeKeys()
    {
        var multi = await ExtractAsync(".yml", MultiYaml);
        Assert.Equal(2, Integer(multi, ConfigFilesSchema.DocumentCount));

        var anchored = await ExtractAsync(".yaml", AnchorYaml);
        Assert.True(Integer(anchored, ConfigFilesSchema.AnchorCount) >= 1);
        Assert.True(Integer(anchored, ConfigFilesSchema.AliasCount) >= 1);
        Assert.True(Integer(anchored, ConfigFilesSchema.MergeKeyCount) >= 1);
        Assert.True(Integer(anchored, ConfigFilesSchema.MaxDepth) >= 2);
    }

    [Fact]
    public async Task Yaml_PublishesTheDirectiveVersion()
    {
        var values = await ExtractAsync(".yaml", "%YAML 1.2\n---\nname: demo\n");
        Assert.Equal("1.2", Text(values, ConfigFilesSchema.FormatVersion));
    }

    [Fact]
    public async Task Toml_PublishesTablesArraysOfTablesAndKeys()
    {
        var values = await ExtractAsync(".toml", TomlSample);

        Assert.Equal("toml", Text(values, ConfigFilesSchema.Format));
        Assert.True(Bool(values, ConfigFilesSchema.Valid));
        Assert.True(Integer(values, ConfigFilesSchema.TableCount) >= 3);
        Assert.True(Integer(values, ConfigFilesSchema.ArrayOfTablesCount) >= 1);
        Assert.True(Integer(values, ConfigFilesSchema.KeyCount) >= 8);
        Assert.True(Integer(values, ConfigFilesSchema.CommentCount) >= 1);
        Assert.Contains("owner", Text(values, ConfigFilesSchema.TopLevelTables), StringComparison.Ordinal);
        Assert.Contains("products", Text(values, ConfigFilesSchema.TopLevelTables), StringComparison.Ordinal);
        Assert.DoesNotContain(values, value => value.Key == ConfigFilesSchema.MappingCount);
    }

    [Theory]
    [InlineData(".yaml", "name: [unterminated")]
    [InlineData(".toml", "name = \"unterminated")]
    [InlineData(".yaml", "name: \"unterminated")]
    public async Task InvalidInput_ReportsCodeAndPositionWithoutATree(string extension, string text)
    {
        var values = await ExtractAsync(extension, text);

        Assert.False(Bool(values, ConfigFilesSchema.Valid));
        Assert.False(string.IsNullOrWhiteSpace(Text(values, ConfigFilesSchema.ErrorCode)));
        Assert.True(Integer(values, ConfigFilesSchema.ErrorLine) >= 1);
        Assert.DoesNotContain(values, value => value.Key is ConfigFilesSchema.MappingCount
            or ConfigFilesSchema.ScalarCount
            or ConfigFilesSchema.TableCount
            or ConfigFilesSchema.KeyCount
            or ConfigFilesSchema.TopLevelKeys
            or ConfigFilesSchema.TopLevelTables);
    }

    [Fact]
    public async Task Preview_IsDeterministicAndOmittedWhenTheRasterizerIsUnavailable()
    {
        var bytes = Encoding.UTF8.GetBytes(SingleYaml);
        var first = await PreviewAsync(bytes, new ConfigFilesPreviewPlugin());
        var second = await PreviewAsync(bytes, new ConfigFilesPreviewPlugin());
        Assert.Equal(first, second);
        Assert.True(first.Length > 8);

        var metadata = await ExtractAsync(".yaml", SingleYaml);
        Assert.True(Bool(metadata, ConfigFilesSchema.Valid));

        var omitted = await new ConfigFilesPreviewPlugin(ConfigFilesPluginOptions.Default, new UnavailableRenderer())
            .GeneratePreviewAsync(
                new MediaItem(".yaml", "application/yaml", bytes.Length),
                new ByteArrayMediaSource(bytes),
                progress: null,
                CancellationToken.None);
        Assert.Empty(omitted.Artifacts);
    }

    [Fact]
    public async Task Source_IsReadOnceAndOversizedInputIsRejected()
    {
        var bytes = Encoding.UTF8.GetBytes("name: demo\n");
        var source = new ByteArrayMediaSource(bytes);
        await new ConfigFilesMetadataPlugin().ExtractAsync(
            new MediaItem(".yaml", null, bytes.Length), source, null, CancellationToken.None);
        Assert.Equal(1, source.ReadCount);

        var limited = new ConfigFilesMetadataPlugin(new ConfigFilesPluginOptions(maxSourceBytes: 4));
        await Assert.ThrowsAsync<ConfigFilesSourceTooLargeException>(() => limited.ExtractAsync(
            new MediaItem(".yaml", null, bytes.Length),
            new ByteArrayMediaSource(bytes),
            null,
            CancellationToken.None));
    }

    [Fact]
    public async Task Cancellation_IsHonoured()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ConfigFilesMetadataPlugin().ExtractAsync(
            new MediaItem(".yaml", null, 4),
            new ByteArrayMediaSource("a: 1"u8.ToArray()),
            null,
            source.Token));
    }

    [Fact]
    public async Task Host_PublishesMetadataAndAnIndexTimePage()
    {
        var bytes = Encoding.UTF8.GetBytes(TomlSample);
        var results = await CreateManager().ProcessAsync(
            new MediaItem(".toml", "application/toml", bytes.Length),
            _ => Task.FromResult<Stream>(new MemoryStream(bytes)));

        Assert.Equal(2, results.Count);
        Assert.All(results, result => Assert.False(result.Failed));
        Assert.Contains(results, result => result.Schema?.Id == ConfigFilesSchema.MetadataSchemaId);
        var preview = Assert.Single(results, result => result.Schema?.Id == ConfigFilesSchema.PreviewSchemaId);
        Assert.Equal("image/png", Assert.Single(preview.Preview!.Artifacts).ContentType);

        var plugin = new ConfigFilesPreviewPlugin();
        Assert.True(plugin.Descriptor.IndexTimePreview);
        Assert.True(plugin.Descriptor.Priority > 0);
    }

    [Fact]
    public async Task TextPlugin_StillPublishesAlongsideTheStructuredRecord()
    {
        var bytes = Encoding.UTF8.GetBytes(SingleYaml);
        var manager = new MediaExtensionManager(
        [
            new MediaProvider("SkyCD.Plugin.Text", "1.0.0", new TextMetadataPlugin()),
            new MediaProvider("SkyCD.Plugin.Text", "1.0.0", new TextPreviewPlugin()),
            new MediaProvider(PluginId, "1.0.0", new ConfigFilesMetadataPlugin()),
            new MediaProvider(PluginId, "1.0.0", new ConfigFilesPreviewPlugin())
        ]);

        var results = await manager.ProcessAsync(
            new MediaItem(".yaml", "text/yaml", bytes.Length),
            _ => Task.FromResult<Stream>(new MemoryStream(bytes)));

        Assert.Contains(results, result => result.Schema?.Id == "skycd.text.metadata" && !result.Failed);
        Assert.Contains(results, result => result.Schema?.Id == ConfigFilesSchema.MetadataSchemaId && !result.Failed);
        Assert.Contains(results, result => result.Schema?.Id == "skycd.text.preview" && !result.Failed);
        Assert.Contains(results, result => result.Schema?.Id == ConfigFilesSchema.PreviewSchemaId && !result.Failed);
    }

    [Fact]
    public void AssemblyDiscovery_FindsBothCapabilities()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(typeof(ConfigFilesMetadataPlugin).Assembly);

        Assert.Equal(PluginId, plugin.Id);
        Assert.Equal(2, plugin.Capabilities.Count);
        Assert.Contains(plugin.Capabilities, capability => capability is IMediaMetadataCapability);
        Assert.Contains(plugin.Capabilities, capability => capability is IMediaPreviewCapability);
    }

    [Fact]
    public void OfficeImoPackages_ShareOneVersion()
    {
        var root = FindRepositoryRoot();
        var versions = Directory.EnumerateFiles(Path.Combine(root, "Plugins"), "*.csproj", SearchOption.AllDirectories)
            .SelectMany(path => Regex.Matches(
                File.ReadAllText(path),
                "PackageReference Include=\"(OfficeIMO\\.[^\"]+)\" Version=\"([^\"]+)\""))
            .Select(match => match.Groups[2].Value)
            .Distinct()
            .ToList();

        Assert.NotEmpty(versions);
        Assert.Single(versions);
    }


    [Theory]
    [InlineData("package.json", "{\"name\":\"private-value\"}", "json", 1)]
    [InlineData("settings.jsonc", "{/* comment */\"name\":\"private-value\",}", "jsonc", 1)]
    [InlineData("WIN.INI", "[section]\nname=private-value", "ini", 1)]
    [InlineData(".git/config", "[remote \"origin\"]\nurl = private-value", "git-config", 1)]
    [InlineData(".gitmodules", "[submodule \"one\"]\npath = private-value", "git-config", 1)]
    [InlineData(".gitattributes", "*.txt text", "gitattributes", 0)]
    [InlineData(".gitignore", "# comment\nprivate-value", "ignore", 0)]
    [InlineData(".editorconfig", "[*.cs]\nindent_style = private-value", "editorconfig", 1)]
    [InlineData(".npmrc", "//registry/:_authToken=private-value", "npmrc", 1)]
    [InlineData("app.properties", "name=private-value", "java-properties", 1)]
    [InlineData("app.desktop", "[Desktop Entry]\nName=private-value", "desktop-entry", 1)]
    [InlineData("app.service", "[Service]\nExecStart=private-value", "systemd", 1)]
    [InlineData("fstab", "private-value /media cd9660 ro 0 0", "fstab", 0)]
    [InlineData("printcap", "private-value:lp=/dev/lp:", "bsd-capability", 0)]
    [InlineData(".ssh/config", "Host private-value\nUser private-value", "ssh-config", 1)]
    [InlineData("rc.conf", "name=private-value", "rc-conf", 1)]
    [InlineData("autorun.inf", "[autorun]\nopen=private-value", "inf", 1)]
    [InlineData("web.config", "<configuration><setting value=\"private-value\"/></configuration>", "xml-config", 1)]
    [InlineData("Info.plist", "<plist><dict><key>Name</key><string>private-value</string></dict></plist>", "plist", 1)]
    public async Task HostExtractsStructuralMetadata(string name, string content, string format, int keyCount)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        var item = new MediaItem(Path.GetExtension(name), ConfigFileContentType.Detect(name), bytes.Length);
        var results = await CreateManager().ProcessAsync(item,
            _ => Task.FromResult<Stream>(new MemoryStream(bytes)));

        var result = Assert.Single(results);
        Assert.False(result.Failed);
        var values = Assert.IsType<MediaExtractionResult>(result.Metadata).Values;
        Assert.True(Bool(values, ConfigFilesSchema.Valid));
        Assert.Equal(format, Text(values, ConfigFilesSchema.Format));
        Assert.Equal(keyCount, values.Single(value => value.Key == ConfigFilesSchema.KeyCount).Integer);
        Assert.DoesNotContain(values, value => value.Text?.Contains("private-value", StringComparison.Ordinal) == true);
    }

    [Theory]
    [InlineData("config")]
    [InlineData("misc/config")]
    [InlineData("misc/unknown.conf")]
    public void AmbiguousNamesDoNotSelectAConfigReader(string name)
    {
        var item = new MediaItem(Path.GetExtension(name), ConfigFileContentType.Detect(name), 10);
        Assert.Empty(CreateManager().ResolveProviders(item));
    }

    private static async Task<System.Collections.Generic.IReadOnlyList<MediaMetadataValue>> ExtractAsync(
        string extension, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var result = await new ConfigFilesMetadataPlugin().ExtractAsync(
            new MediaItem(extension, null, bytes.Length),
            new ByteArrayMediaSource(bytes),
            progress: null,
            CancellationToken.None);
        return result.Values;
    }

    private static async Task<byte[]> PreviewAsync(byte[] bytes, ConfigFilesPreviewPlugin plugin)
    {
        var result = await plugin.GeneratePreviewAsync(
            new MediaItem(".yaml", "application/yaml", bytes.Length),
            new ByteArrayMediaSource(bytes),
            progress: null,
            CancellationToken.None);
        return Assert.Single(result.Artifacts).Data.ToArray();
    }

    private static MediaExtensionManager CreateManager() =>
        new(
        [
            new MediaProvider(PluginId, "1.0.0", new ConfigFilesMetadataPlugin()),
            new MediaProvider(PluginId, "1.0.0", new ConfigFilesPreviewPlugin())
        ]);

    private static string Text(System.Collections.Generic.IReadOnlyList<MediaMetadataValue> values, string key) =>
        values.Single(value => value.Key == key).Text!;

    private static bool Bool(System.Collections.Generic.IReadOnlyList<MediaMetadataValue> values, string key) =>
        values.Single(value => value.Key == key).Boolean!.Value;

    private static long Integer(System.Collections.Generic.IReadOnlyList<MediaMetadataValue> values, string key) =>
        values.Single(value => value.Key == key).Integer!.Value;

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "SkyCD.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new InvalidOperationException("Could not locate the repository root.");
    }
}
