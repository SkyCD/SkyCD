namespace SkyCD.Plugin.Runtime.Configuration;

/// <summary>
/// Host side result of a plugin configuration flow.
/// </summary>
public sealed class PluginConfigurationOutcome
{
    /// <summary>
    /// Gets the outcome of the configuration flow.
    /// </summary>
    public required PluginConfigurationStatus Status { get; init; }

    /// <summary>Gets the newly created draft, owned by the caller until disposal.</summary>
    public PluginConfigurationPageSession? Page { get; init; }

    /// <summary>
    /// Gets the typed settings snapshot used to create a draft, or the validated snapshot returned on acceptance.
    /// </summary>
    public PluginSettingsSnapshot? Settings { get; init; }

    /// <summary>
    /// Gets an optional failure description.
    /// </summary>
    public string? Error { get; init; }

    /// <summary>
    /// Gets whether the requested operation succeeded; persistence is a separate host action.
    /// </summary>
    public bool IsSuccess => Status == PluginConfigurationStatus.Succeeded;
}
