using System;
using System.Collections.Generic;
using SkyCD.Plugin.Metadata.ConfigFiles.Models;

namespace SkyCD.Plugin.Metadata.ConfigFiles.Parsing;

internal sealed class PageBuilder
{
    private readonly ConfigFilesPluginOptions options;
    private readonly List<ConfigFilesPreviewLine> lines = new();
    private int characters;

    public PageBuilder(ConfigFilesPluginOptions options)
    {
        this.options = options;
    }

    public IReadOnlyList<ConfigFilesPreviewLine> Lines => lines;

    public void AddComment(string indent, string? comment)
    {
        if (string.IsNullOrEmpty(comment))
        {
            return;
        }

        var normalized = comment.Replace("\r\n", "\n").Replace('\r', '\n');
        foreach (var line in normalized.Split('\n'))
        {
            AddCommentLine(indent, line);
        }
    }

    public void AddCommentLine(string indent, string comment)
    {
        var text = comment.Trim();
        if (text.Length == 0)
        {
            return;
        }

        if (!text.StartsWith('#'))
        {
            text = "# " + text;
        }

        Add(new ConfigFilesPreviewLine(
        [
            new ConfigFilesPreviewSpan(ConfigFilesSpanKind.Value, indent),
            new ConfigFilesPreviewSpan(ConfigFilesSpanKind.Comment, text)
        ]));
    }

    public void AddKeyValue(string indent, string key, string value, string? trailingComment)
    {
        var spans = new List<ConfigFilesPreviewSpan>
        {
            new(ConfigFilesSpanKind.Value, indent),
            new(ConfigFilesSpanKind.Key, key),
            new(ConfigFilesSpanKind.Value, ": " + value)
        };
        AppendComment(spans, trailingComment);
        Add(new ConfigFilesPreviewLine(spans));
    }

    public void AddKeyLine(string indent, string key, string? trailingComment)
    {
        var spans = new List<ConfigFilesPreviewSpan>
        {
            new(ConfigFilesSpanKind.Value, indent),
            new(ConfigFilesSpanKind.Key, key)
        };
        AppendComment(spans, trailingComment);
        Add(new ConfigFilesPreviewLine(spans));
    }

    public void AddValueLine(string indent, string value, string? trailingComment)
    {
        var spans = new List<ConfigFilesPreviewSpan>
        {
            new(ConfigFilesSpanKind.Value, indent + value)
        };
        AppendComment(spans, trailingComment);
        Add(new ConfigFilesPreviewLine(spans));
    }

    private static void AppendComment(List<ConfigFilesPreviewSpan> spans, string? trailingComment)
    {
        if (string.IsNullOrWhiteSpace(trailingComment))
        {
            return;
        }

        var text = trailingComment.Trim();
        if (!text.StartsWith('#'))
        {
            text = "# " + text;
        }

        spans.Add(new ConfigFilesPreviewSpan(ConfigFilesSpanKind.Comment, " " + text));
    }

    private void Add(ConfigFilesPreviewLine line)
    {
        if (lines.Count >= options.MaxRenderedLines || characters >= options.MaxRenderedCharacters)
        {
            return;
        }

        var length = 0;
        foreach (var span in line.Spans)
        {
            length += span.Text.Length;
        }

        if (length == 0)
        {
            return;
        }

        var remaining = options.MaxRenderedCharacters - characters;
        if (length > remaining)
        {
            line = TrimLine(line, remaining);
            length = remaining;
        }

        if (line.Spans.Count == 0)
        {
            return;
        }

        lines.Add(line);
        characters += length;
    }

    private static ConfigFilesPreviewLine TrimLine(ConfigFilesPreviewLine line, int remaining)
    {
        var spans = new List<ConfigFilesPreviewSpan>();
        foreach (var span in line.Spans)
        {
            if (remaining <= 0)
            {
                break;
            }

            if (span.Text.Length <= remaining)
            {
                spans.Add(span);
                remaining -= span.Text.Length;
                continue;
            }

            spans.Add(span with { Text = span.Text[..remaining] });
            remaining = 0;
        }

        return new ConfigFilesPreviewLine(spans);
    }
}
