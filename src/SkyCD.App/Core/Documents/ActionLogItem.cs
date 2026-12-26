using System;
using System.Reflection;
using System.Text.Json.Serialization;
using SkyCD.SDK.Database.ActionLog;

namespace SkyCD.Documents;

/// <summary>A persisted action log entry.</summary>
public sealed class ActionLogItem : IActionLogItem
{
    [JsonPropertyName("id")]
    public Guid Id { get; init; }

    [JsonPropertyName("model_type")]
    public required string ModelTypeName { get; init; }

    [JsonIgnore]
    public Type ModelType => Type.GetType(ModelTypeName, ResolveModelAssembly, null, throwOnError: true)!;

    private static Assembly ResolveModelAssembly(AssemblyName assemblyName) =>
        string.Equals(assemblyName.Name, "SkyCD.Documents", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(assemblyName.Name, "SkyCD.Core", StringComparison.OrdinalIgnoreCase)
            ? typeof(ActionLogItem).Assembly
            : Assembly.Load(assemblyName);

    [JsonPropertyName("item_id")]
    public required string ItemId { get; init; }

    [JsonPropertyName("date")]
    public DateTimeOffset Date { get; init; }

    [JsonPropertyName("plugin_id")]
    public string? PluginId { get; init; }

    [JsonPropertyName("operation")]
    public ActionLogOperation Operation { get; init; }

    [JsonPropertyName("collection_name")]
    public required string CollectionName { get; init; }
}
