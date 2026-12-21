using System;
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
    public Type ModelType => Type.GetType(ModelTypeName, throwOnError: true)!;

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
