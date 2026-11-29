using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Metadata.ConfigFiles.Models;

namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal static class ConfigFilesDocumentReader
{
    private static readonly Dictionary<string, IConfigFormatReader> Readers = new(StringComparer.OrdinalIgnoreCase)
    {
        [".yaml"] = new YamlFormatReader(),
        [".toml"] = new TomlFormatReader(),
        [".json"] = new JsonFormatReader(),
        [".jsonc"] = new JsonFormatReader(true),
        [".ini"] = new IniFormatReader(),
        [".gitconfig"] = new GitConfigFormatReader(),
        [".gitmodules"] = new GitConfigFormatReader(),
        [".gitattributes"] = new GitAttributesFormatReader(),
        [".gitignore"] = new IgnoreFormatReader(),
        [".dockerignore"] = new IgnoreFormatReader(),
        [".npmignore"] = new IgnoreFormatReader(),
        [".editorconfig"] = new EditorConfigFormatReader(),
        [".properties"] = new JavaPropertiesFormatReader(),
        [".desktop"] = new DesktopEntryFormatReader(),
        [".directory"] = new DesktopEntryFormatReader(),
        [".service"] = new SystemdFormatReader(),
        [".timer"] = new SystemdFormatReader(),
        [".socket"] = new SystemdFormatReader(),
        [".mount"] = new SystemdFormatReader(),
        [".target"] = new SystemdFormatReader(),
        [".path"] = new SystemdFormatReader(),
        [".automount"] = new SystemdFormatReader(),
        [".slice"] = new SystemdFormatReader(),
        [".scope"] = new SystemdFormatReader(),
        [".swap"] = new SystemdFormatReader(),
        [".inf"] = new InfFormatReader(),
        [".npmrc"] = new NpmRcFormatReader(),
        [".plist"] = new PlistFormatReader(),
        ["git-config"] = new GitConfigFormatReader(),
        ["fstab"] = new FstabFormatReader(),
        ["capability"] = new CapabilityFormatReader(),
        ["ssh-config"] = new SshConfigFormatReader(),
        ["rc-conf"] = new RcConfFormatReader(),
        ["xml-config"] = new XmlConfigFormatReader(),
    };

    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["application/yaml"] = ".yaml",
        ["text/yaml"] = ".yaml",
        ["text/x-yaml"] = ".yaml",
        ["application/toml"] = ".toml",
        ["text/toml"] = ".toml",
        ["application/x-toml"] = ".toml",
        ["application/json"] = ".json",
        ["application/jsonc"] = ".jsonc",
        ["text/x-ini"] = ".ini",
        ["text/x-git-config"] = "git-config",
        ["text/x-fstab"] = "fstab",
        ["text/x-bsd-capability"] = "capability",
        ["text/x-ssh-config"] = "ssh-config",
        ["text/x-rc-conf"] = "rc-conf",
        ["application/x-skycd-xml-config"] = "xml-config",
    };

    public static IReadOnlyList<string> Extensions { get; } = [.. Readers.Keys.Where(extension => extension.StartsWith('.')), ".yml"];

    public static IReadOnlyList<string> MediaTypes { get; } = [.. ContentTypes.Keys];

    public static IConfigFormatReader? Resolve(MediaItem item)
    {
        var contentType = item.ContentType?.Split(';', 2)[0].Trim();
        if (contentType is not null && ContentTypes.TryGetValue(contentType, out var extension))
        {
            return Readers[extension];
        }

        return Readers.GetValueOrDefault(item.Extension.Equals(".yml", StringComparison.OrdinalIgnoreCase)
            ? ".yaml"
            : item.Extension);
    }

    internal static ConfigFilesFacts Invalid(string format, long byteLength, string? code = null, int line = 0, int column = 0)
    {
        return new ConfigFilesFacts
        {
            Format = format,
            Valid = false,
            ByteLength = byteLength,
            ErrorCode = string.IsNullOrEmpty(code) ? "invalid" : code,
            ErrorLine = line > 0 ? line : null,
            ErrorColumn = column > 0 ? column : null
        };
    }
}
