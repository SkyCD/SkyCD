using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using OfficeIMO.Toml;
using SkyCD.Plugin.Metadata.ConfigFiles.Models;

namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class TomlFormatReader : IConfigFormatReader
{
    public string Format => "toml";

    public ConfigFilesFacts Read(byte[] bytes, ConfigFilesPluginOptions options, CancellationToken cancellationToken)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            return ReadToml(stream, bytes.LongLength, options, cancellationToken);
        }
        catch (TomlException exception)
        {
            return ConfigFilesDocumentReader.Invalid(Format, bytes.LongLength, exception.Code, exception.Line, exception.Column);
        }
    }

    private static ConfigFilesFacts ReadToml(
        Stream stream,
        long byteLength,
        ConfigFilesPluginOptions options,
        CancellationToken cancellationToken)
    {
        using var document = TomlDocument.Load(stream, TomlLoadOptions.UntrustedDefaults);
        cancellationToken.ThrowIfCancellationRequested();

        var page = new PageBuilder(options);
        var tableCount = 0;
        var arrayOfTablesCount = 0;
        var keyCount = 0;
        var maxDepth = 0;
        var commentCount = 0;
        var topLevel = new List<string>();

        WalkToml(document.Root, 1, string.Empty, page, ref tableCount, ref arrayOfTablesCount, ref keyCount,
            ref maxDepth, ref commentCount, topLevel, options.MaxTopLevelNames, isRoot: true);

        return new ConfigFilesFacts
        {
            Format = "toml",
            Valid = true,
            ByteLength = byteLength,
            MaxDepth = maxDepth,
            CommentCount = commentCount,
            DuplicateKeyCount = 0,
            TableCount = tableCount,
            ArrayOfTablesCount = arrayOfTablesCount,
            KeyCount = keyCount,
            TopLevelTables = topLevel,
            Lines = page.Lines
        };
    }

    private static void WalkToml(
        TomlNode? node,
        int depth,
        string indent,
        PageBuilder page,
        ref int tableCount,
        ref int arrayOfTablesCount,
        ref int keyCount,
        ref int maxDepth,
        ref int commentCount,
        List<string> topLevel,
        int maxTopLevel,
        bool isRoot)
    {
        if (node is null)
        {
            return;
        }

        if (depth > maxDepth)
        {
            maxDepth = depth;
        }

        if (node is TomlTable table)
        {
            if (!isRoot && table.TableKind != TomlTableKind.Root)
            {
                tableCount++;
            }

            foreach (var entry in table)
            {
                keyCount++;
                var child = entry.Value;
                commentCount += child.LeadingComments.Count;
                if (!string.IsNullOrEmpty(child.TrailingComment))
                {
                    commentCount++;
                }

                foreach (var leading in child.LeadingComments)
                {
                    page.AddCommentLine(indent, leading);
                }
                if (isRoot && topLevel.Count < maxTopLevel && child is TomlTable or TomlTableArray)
                {
                    topLevel.Add(Trim(entry.Key, maxTopLevel * 4));
                }

                if (child is TomlTable childTable && childTable.TableKind != TomlTableKind.Inline)
                {
                    page.AddKeyLine(indent, "[" + entry.Key + "]", child.TrailingComment);
                    WalkToml(child, depth + 1, indent + "  ", page, ref tableCount, ref arrayOfTablesCount,
                        ref keyCount, ref maxDepth, ref commentCount, topLevel, maxTopLevel, isRoot: false);
                }
                else if (child is TomlTableArray tableArray)
                {
                    arrayOfTablesCount++;
                    var itemIndex = 0;
                    foreach (var item in tableArray)
                    {
                        page.AddKeyLine(indent, "[[" + entry.Key + "]]", itemIndex == 0 ? child.TrailingComment : null);
                        WalkToml(item, depth + 1, indent + "  ", page, ref tableCount, ref arrayOfTablesCount,
                            ref keyCount, ref maxDepth, ref commentCount, topLevel, maxTopLevel, isRoot: false);
                        itemIndex++;
                    }
                }
                else
                {
                    page.AddKeyValue(indent, entry.Key, DescribeToml(child), child.TrailingComment);
                    if (child is TomlTable inline)
                    {
                        WalkToml(inline, depth + 1, indent + "  ", page, ref tableCount, ref arrayOfTablesCount,
                            ref keyCount, ref maxDepth, ref commentCount, topLevel, maxTopLevel, isRoot: false);
                    }
                }
            }

            return;
        }

        page.AddValueLine(indent, DescribeToml(node), node.TrailingComment);
    }

    private static string DescribeToml(TomlNode node)
    {
        if (node.Kind is TomlNodeKind.Array)
        {
            return node is TomlArray array ? "[" + array.Count + "]" : "[]";
        }

        if (node.Kind is TomlNodeKind.Table or TomlNodeKind.TableArray)
        {
            return string.Empty;
        }

        return node.AsString() ?? string.Empty;
    }

    private static string Trim(string value, int maximum) =>
        value.Length <= maximum ? value : value[..maximum];
}
