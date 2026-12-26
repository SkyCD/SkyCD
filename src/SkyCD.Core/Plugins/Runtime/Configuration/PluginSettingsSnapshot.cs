using System;
using System.Linq;
using System.Text.Json.Nodes;
using SkyCD.Plugin.Runtime.Storage;

namespace SkyCD.Plugin.Runtime.Configuration;

/// <summary>
/// A typed plugin settings model projected into its persisted JSON shape, so several Options pages can be
/// merged relative to the snapshot they started from before the host writes the shared table record.
/// </summary>
public sealed class PluginSettingsSnapshot
{
    public Type SettingsType { get; }

    public JsonObject Values { get; }

    public PluginSettingsSnapshot(Type settingsType, JsonObject values)
    {
        ArgumentNullException.ThrowIfNull(settingsType);
        ArgumentNullException.ThrowIfNull(values);
        SettingsType = settingsType;
        Values = values;
    }

    public static PluginSettingsSnapshot Default(Type settingsType)
    {
        ArgumentNullException.ThrowIfNull(settingsType);
        return FromModel(settingsType, Activator.CreateInstance(settingsType));
    }

    public static PluginSettingsSnapshot FromModel(Type settingsType, object? model) =>
        new(settingsType, PluginModelSerializer.Serialize(model, settingsType));

    public static PluginSettingsSnapshot FromModel<TModel>(TModel model) where TModel : class =>
        FromModel(typeof(TModel), model);

    public object ToObject() => PluginModelSerializer.Deserialize(SettingsType, Values);

    public TModel ToModel<TModel>() where TModel : class => (TModel)ToObject();

    public static PluginSettingsSnapshot Merge(
        PluginSettingsSnapshot? previous,
        PluginSettingsSnapshot initial,
        PluginSettingsSnapshot accepted)
    {
        ArgumentNullException.ThrowIfNull(initial);
        ArgumentNullException.ThrowIfNull(accepted);
        var result = new JsonObject();
        if (previous is not null)
        {
            foreach (var (key, value) in previous.Values)
            {
                result[key] = value?.DeepClone();
            }
        }

        foreach (var (key, value) in accepted.Values)
        {
            var changed = !initial.Values.TryGetPropertyValue(key, out var initialValue)
                          || !JsonNode.DeepEquals(initialValue, value);
            if (changed)
            {
                result[key] = value?.DeepClone();
            }
        }

        foreach (var key in initial.Values.Select(static pair => pair.Key))
        {
            if (!accepted.Values.ContainsKey(key))
            {
                result.Remove(key);
            }
        }

        return new PluginSettingsSnapshot(accepted.SettingsType, result);
    }
}
