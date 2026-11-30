using System.Collections.Generic;
using SkyCD.Plugin.Feature.GenDesc.Models;

namespace SkyCD.Plugin.Feature.GenDesc.ViewModels;

public sealed record GenDescTemplateTreeNode(
    string Title,
    string Site,
    string? Category,
    string? Language,
    IReadOnlyList<GenDescTemplateTreeNode> Children,
    TemplateInfo? Template = null,
    bool IsExpanded = true,
    string? LanguageFlag = null,
    bool IsSiteLayout = false)
{
    public bool HasActions => Template is not null || IsSiteLayout;
    public bool IsCategory => Category is not null && Language is null;
    public bool IsTemplate => Template is not null;
}
