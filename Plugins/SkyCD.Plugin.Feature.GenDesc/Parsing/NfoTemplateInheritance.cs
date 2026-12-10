using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using SkyCD.Plugin.Feature.GenDesc.Exceptions;

namespace SkyCD.Plugin.Feature.GenDesc.Parsing;

internal static partial class NfoTemplateInheritance
{
    internal const string StarterLayout = "  {{ block header }}\n{{ Title }}\n{{ endblock }}\n\n  {{ block body }}\n{{ endblock }}\n";

    public static bool UsesLayout(string source) => ExtendsDirective().IsMatch(source);

    public static string Compose(string source, string? layout, string site)
    {
        if (!UsesLayout(source))
        {
            return source;
        }

        if (layout is null)
        {
            throw new TemplateSyntaxException($"site '{site}' has no saved base NFO template",
                "nfo_base_missing", site);
        }

        var directive = ExtendsDirective().Match(source);
        var overrides = ReadBlocks(source[directive.Length..], overridesOnly: true);
        var blocks = ReadBlocks(layout, overridesOnly: false);
        foreach (var name in overrides.Keys)
        {
            if (!blocks.ContainsKey(name))
            {
                throw new TemplateSyntaxException($"block '{name}' is not declared by the site base",
                    "nfo_block_undeclared", name);
            }
        }

        var result = new StringBuilder();
        var offset = 0;
        foreach (var (name, block) in blocks.OrderBy(pair => pair.Value.Start))
        {
            result.Append(layout.AsSpan(offset, block.Start - offset));
            result.Append(overrides.TryGetValue(name, out var replacement)
                ? ParentCall().Replace(replacement.Body, _ => block.Body)
                : block.Body);
            offset = block.End;
        }

        return result.Append(layout.AsSpan(offset)).ToString();
    }

    public static string RenderBaseSource(string layout)
    {
        var blocks = ReadBlocks(layout, overridesOnly: false);
        var result = new StringBuilder();
        var offset = 0;
        foreach (var block in blocks.Values.OrderBy(block => block.Start))
        {
            result.Append(layout.AsSpan(offset, block.Start - offset)).Append(block.Body);
            offset = block.End;
        }

        return result.Append(layout.AsSpan(offset)).ToString();
    }

    private static Dictionary<string, Block> ReadBlocks(string source, bool overridesOnly)
    {
        if (UsesLayout(source))
        {
            throw new TemplateSyntaxException("a base NFO cannot extend another layout",
                "nfo_base_extends_layout");
        }

        var blocks = new Dictionary<string, Block>(StringComparer.Ordinal);
        Match? opening = null;
        var offset = 0;
        foreach (Match directive in BlockDirective().Matches(source))
        {
            if (directive.Groups["name"].Success)
            {
                if (opening is not null)
                {
                    throw new TemplateSyntaxException("named NFO blocks cannot be nested",
                        "nfo_nested_blocks");
                }

                CheckOutsideBlock(source.AsSpan(offset, directive.Index - offset), overridesOnly);
                opening = directive;
                continue;
            }

            if (opening is null)
            {
                throw new TemplateSyntaxException("endblock has no matching block",
                    "nfo_unmatched_endblock");
            }

            var name = opening.Groups["name"].Value;
            var bodyStart = opening.Index + opening.Length;
            offset = directive.Index + directive.Length;
            if (!blocks.TryAdd(name, new Block(opening.Index, offset, source[bodyStart..directive.Index])))
            {
                throw new TemplateSyntaxException($"block '{name}' is declared more than once",
                    "nfo_duplicate_block", name);
            }

            opening = null;
        }

        if (opening is not null)
        {
            throw new TemplateSyntaxException($"block '{opening.Groups["name"].Value}' is missing endblock",
                "nfo_missing_endblock", opening.Groups["name"].Value);
        }

        CheckOutsideBlock(source.AsSpan(offset), overridesOnly);
        if (!overridesOnly && ParentCall().IsMatch(source))
        {
            throw new TemplateSyntaxException("parent() can only be used inside a child override",
                "nfo_parent_outside_override");
        }

        return blocks;
    }

    private static void CheckOutsideBlock(ReadOnlySpan<char> text, bool overridesOnly)
    {
        if (overridesOnly && !text.IsWhiteSpace())
        {
            throw new TemplateSyntaxException("put inherited NFO content inside a named block",
                "nfo_content_outside_block");
        }
    }

    private sealed record Block(int Start, int End, string Body);

    [GeneratedRegex(@"\A\s*\{\{[ \t]*extends[ \t]*\}\}[ \t]*(?:\r?\n|$)", RegexOptions.CultureInvariant)]
    private static partial Regex ExtendsDirective();

    [GeneratedRegex(@"^[ \t]*\{\{[ \t]*(?:block[ \t]+(?<name>[a-zA-Z_][a-zA-Z0-9_]*)|endblock)[ \t]*\}\}[ \t]*(?:\r?\n|$)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex BlockDirective();

    [GeneratedRegex(@"\{\{[ \t]*parent\(\)[ \t]*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex ParentCall();
}
