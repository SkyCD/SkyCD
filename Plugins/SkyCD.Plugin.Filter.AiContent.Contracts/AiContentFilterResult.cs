namespace SkyCD.Plugin.Filter.AiContent.Contracts;

/// <summary>Verdict for one evaluated file. Excluded files are skipped while adding or scanning.</summary>
public sealed record AiContentFilterResult(bool IsExcluded, string? Reason)
{
    public static AiContentFilterResult Included(string? reason = null) => new(false, reason);

    public static AiContentFilterResult Excluded(string reason) => new(true, reason);
}
