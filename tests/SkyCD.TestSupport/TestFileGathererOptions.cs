using System.Collections.Generic;

namespace SkyCD.TestSupport;

public sealed record TestFileGathererOptions(string SchemaId, int SchemaVersion = 1)
{
    public IReadOnlyList<string> Extensions { get; init; } = [];
    public IReadOnlyList<string> ContentTypes { get; init; } = [];
    public int Priority { get; init; }
    public bool IsOptIn { get; init; }
}
