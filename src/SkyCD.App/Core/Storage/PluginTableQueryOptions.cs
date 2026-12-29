using System;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using SkyCD.Core.Storage.Exceptions;
using SkyCD.Database.CouchbaseLite.Queries;
using SkyCD.Documents;
using SkyCD.Plugin.Runtime.Storage;
using SkyCD.SDK.Database.ActionLog;

namespace SkyCD.Core.Storage;

internal static class PluginTableQueryOptions
{
    internal static LinqQueryOptions Instance { get; } = new()
    {
        MapField = property => new LinqQueryField(
            property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
                ?? PluginModelSerializer.Options.PropertyNamingPolicy?.ConvertName(property.Name)
                ?? property.Name,
            property.Name),
        ConvertValue = value => value is DateTime or DateTimeOffset
            ? JsonSerializer.Serialize(value, value.GetType(), PluginModelSerializer.Options).Trim('"')
            : null,
        GetEqualityPattern = GetHistoricalModelTypePattern,
        CreateUnsupportedException = operation => new UnsupportedPluginQueryException(operation)
    };

    private static string? GetHistoricalModelTypePattern(Type recordType, object value)
    {
        // Action log records retain the assembly identity used when they were written.
        return recordType == typeof(IActionLogItem) && value is Type modelType
            && modelType.Assembly == typeof(ActionLogItem).Assembly && modelType.FullName is { } name
            ? $"^{Regex.Escape(name)}, (SkyCD[.]Core|SkyCD[.]Documents)(,|$)"
            : null;
    }
}
