namespace SkyCD.Plugin.Filter.AiContent.Contracts;

/// <summary>
/// One file evaluated against the filter prompt. <see cref="FullPath"/> is the local
/// filesystem path when the file is directly readable and null for remote entries.
/// </summary>
public sealed record AiContentFilterQuery(
    string FileName,
    string? FullPath,
    long Size,
    string? MimeType,
    string Prompt,
    string TargetId);
