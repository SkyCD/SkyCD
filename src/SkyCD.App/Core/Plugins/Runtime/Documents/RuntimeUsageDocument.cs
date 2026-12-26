using SkyCD.Database.CouchbaseLite.Attributes;

namespace SkyCD.Plugin.Runtime.Documents;

[CouchbaseDocument("runtime_usage")]
public sealed class RuntimeUsageDocument
{
    public string Id { get; set; } = string.Empty;
    public string[] PluginIds { get; set; } = [];
    public bool ManuallyInstalled { get; set; }
    public bool PreferLocal { get; set; }
    public string? PreferredSystemPath { get; set; }
    public bool CleanupPending { get; set; }
}
