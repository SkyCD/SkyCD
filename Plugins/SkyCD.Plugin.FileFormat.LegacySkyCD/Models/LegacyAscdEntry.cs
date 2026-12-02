namespace SkyCD.Plugin.FileFormat.LegacySkyCD.Models;

public sealed class LegacyAscdEntry
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public string? FullPath { get; init; }

    public string? Kind { get; init; }

    public string? Status { get; init; }

    public string? Icon { get; init; }

    public required string ParentId { get; init; }

    public required string Type { get; init; }

    public string PropertiesXml { get; init; } = string.Empty;

    public long SizeBytes { get; init; }

    public long ChildrenCount { get; init; }

    public string? ContentsState { get; init; }

    public string ApplicationId { get; init; } = "<?Application_ID?>";
}