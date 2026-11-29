using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using OfficeIMO;
using OfficeIMO.Yaml;
using SkyCD.Plugin.Metadata.ConfigFiles.Models;

namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class YamlFormatReader : IConfigFormatReader
{
    public string Format => "yaml";

    public ConfigFilesFacts Read(byte[] bytes, ConfigFilesPluginOptions options, CancellationToken cancellationToken)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            return ReadYaml(stream, bytes.LongLength, options, cancellationToken);
        }
        catch (YamlException exception)
        {
            return ConfigFilesDocumentReader.Invalid(Format, bytes.LongLength, exception.Code, exception.Line, exception.Column);
        }
    }

    private static ConfigFilesFacts ReadYaml(
        Stream stream,
        long byteLength,
        ConfigFilesPluginOptions options,
        CancellationToken cancellationToken)
    {
        using var document = YamlDocument.Load(stream, YamlLoadOptions.UntrustedDefaults, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        var page = new PageBuilder(options);
        var mappingCount = 0;
        var sequenceCount = 0;
        var scalarCount = 0;
        var maxDepth = 0;
        var anchorCount = 0;
        var aliasCount = 0;
        var mergeKeyCount = 0;
        var commentCount = 0;
        string? version = null;
        var topLevel = new List<string>();

        foreach (var part in document.Documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(version) && !string.IsNullOrEmpty(part.Version))
            {
                version = part.Version;
            }

            commentCount += CountComment(part.CommentBefore);
            commentCount += CountComment(part.Comment);
            commentCount += CountComment(part.CommentAfter);

            if (part.Root is null)
            {
                continue;
            }

            WalkYaml(part.Root, 1, string.Empty, page, ref mappingCount, ref sequenceCount, ref scalarCount,
                ref maxDepth, ref anchorCount, ref aliasCount, ref mergeKeyCount, ref commentCount, topLevel,
                options.MaxTopLevelNames, isTopLevel: true);
        }

        return new ConfigFilesFacts
        {
            Format = "yaml",
            Valid = true,
            ByteLength = byteLength,
            FormatVersion = string.IsNullOrEmpty(version) ? null : version,
            DocumentCount = document.Documents.Count,
            MappingCount = mappingCount,
            SequenceCount = sequenceCount,
            ScalarCount = scalarCount,
            MaxDepth = maxDepth,
            AnchorCount = anchorCount,
            AliasCount = aliasCount,
            MergeKeyCount = mergeKeyCount,
            CommentCount = commentCount,
            DuplicateKeyCount = CountDuplicateKeys(document.Diagnostics),
            TopLevelKeys = topLevel,
            Lines = page.Lines
        };
    }

    private static void WalkYaml(
        YamlNode node,
        int depth,
        string indent,
        PageBuilder page,
        ref int mappingCount,
        ref int sequenceCount,
        ref int scalarCount,
        ref int maxDepth,
        ref int anchorCount,
        ref int aliasCount,
        ref int mergeKeyCount,
        ref int commentCount,
        List<string> topLevel,
        int maxTopLevel,
        bool isTopLevel)
    {
        if (depth > maxDepth)
        {
            maxDepth = depth;
        }

        if (!string.IsNullOrEmpty(node.Anchor))
        {
            anchorCount++;
        }

        page.AddComment(indent, node.CommentBefore);
        commentCount += CountComment(node.CommentBefore);
        commentCount += CountComment(node.Comment);

        if (node is YamlAlias alias)
        {
            aliasCount++;
            page.AddValueLine(indent, "*" + (alias.Name ?? string.Empty), node.Comment);
            return;
        }

        if (node is YamlMapping mapping)
        {
            mappingCount++;
            if (mapping.Count == 0 && !isTopLevel)
            {
                page.AddValueLine(indent, "{}", node.Comment);
                return;
            }

            foreach (var entry in mapping)
            {
                var keyText = NodeText(entry.Key);
                if (IsMergeKey(entry.Key, keyText))
                {
                    mergeKeyCount++;
                }

                if (isTopLevel && topLevel.Count < maxTopLevel && keyText.Length > 0)
                {
                    topLevel.Add(Trim(keyText, maxTopLevel * 4));
                }

                commentCount += CountComment(entry.Key.CommentBefore);
                commentCount += CountComment(entry.Key.Comment);
                page.AddComment(indent, entry.Key.CommentBefore);

                var value = entry.Value;
                if (value is YamlScalar || value is YamlAlias)
                {
                    CountNode(value, depth + 1, ref mappingCount, ref sequenceCount, ref scalarCount, ref maxDepth,
                        ref anchorCount, ref aliasCount, ref mergeKeyCount, ref commentCount);
                    page.AddKeyValue(indent, keyText, NodeText(value), value.Comment);
                }
                else
                {
                    page.AddKeyLine(indent, keyText, value.Comment);
                    WalkYaml(value, depth + 1, indent + "  ", page, ref mappingCount, ref sequenceCount,
                        ref scalarCount, ref maxDepth, ref anchorCount, ref aliasCount, ref mergeKeyCount,
                        ref commentCount, topLevel, maxTopLevel, isTopLevel: false);
                }

            }

            return;
        }

        if (node is YamlSequence sequence)
        {
            sequenceCount++;
            if (sequence.Count == 0)
            {
                page.AddValueLine(indent, "[]", node.Comment);
                return;
            }

            foreach (var item in sequence)
            {
                if (item is YamlScalar || item is YamlAlias)
                {
                    CountNode(item, depth + 1, ref mappingCount, ref sequenceCount, ref scalarCount, ref maxDepth,
                        ref anchorCount, ref aliasCount, ref mergeKeyCount, ref commentCount);
                    page.AddValueLine(indent + "- ", NodeText(item), item.Comment);
                }
                else
                {
                    page.AddValueLine(indent + "- ", string.Empty, null);
                    WalkYaml(item, depth + 1, indent + "  ", page, ref mappingCount, ref sequenceCount,
                        ref scalarCount, ref maxDepth, ref anchorCount, ref aliasCount, ref mergeKeyCount,
                        ref commentCount, topLevel, maxTopLevel, isTopLevel: false);
                }
            }

            return;
        }

        scalarCount++;
        page.AddValueLine(indent, NodeText(node), node.Comment);
    }

    private static void CountNode(
        YamlNode node,
        int depth,
        ref int mappingCount,
        ref int sequenceCount,
        ref int scalarCount,
        ref int maxDepth,
        ref int anchorCount,
        ref int aliasCount,
        ref int mergeKeyCount,
        ref int commentCount)
    {
        if (depth > maxDepth)
        {
            maxDepth = depth;
        }

        if (!string.IsNullOrEmpty(node.Anchor))
        {
            anchorCount++;
        }

        commentCount += CountComment(node.CommentBefore);
        commentCount += CountComment(node.Comment);

        if (node is YamlAlias)
        {
            aliasCount++;
            return;
        }

        if (node is YamlScalar)
        {
            scalarCount++;
        }
    }

    private static int CountDuplicateKeys(IReadOnlyList<OfficeDiagnostic> diagnostics)
    {
        var count = 0;
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Code.Contains("duplicate", StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }

        return count;
    }

    private static int CountComment(string? comment)
    {
        if (string.IsNullOrEmpty(comment))
        {
            return 0;
        }

        var count = 1;
        foreach (var ch in comment)
        {
            if (ch == '\n')
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsMergeKey(YamlNode key, string text) =>
        (key is YamlScalar scalar && scalar.Kind == YamlScalarKind.Merge) || text == "<<";

    private static string NodeText(YamlNode node)
    {
        if (node is YamlAlias alias)
        {
            return "*" + (alias.Name ?? string.Empty);
        }

        return node.AsString() ?? string.Empty;
    }

    private static string Trim(string value, int maximum) =>
        value.Length <= maximum ? value : value[..maximum];
}
