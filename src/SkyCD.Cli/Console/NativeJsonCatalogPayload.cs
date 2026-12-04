using System.Text.Json;

namespace SkyCD.Cli.Console;

internal static class NativeJsonCatalogPayload
{
    public static bool HasCatalogRows(JsonElement payload)
    {
        var requiresPath = false;
        if (payload.ValueKind == JsonValueKind.Object)
        {
            if (payload.TryGetProperty("nodes", out var nodes))
            {
                payload = nodes;
            }
            else if (payload.TryGetProperty("items", out var items))
            {
                payload = items;
            }
            else if (payload.TryGetProperty("entries", out var entries))
            {
                payload = entries;
                requiresPath = true;
            }
        }

        if (payload.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var row in payload.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object ||
                (requiresPath && (!row.TryGetProperty("path", out var path) ||
                                  path.ValueKind != JsonValueKind.String ||
                                  string.IsNullOrWhiteSpace(path.GetString()))))
            {
                return false;
            }
        }

        return true;
    }
}
