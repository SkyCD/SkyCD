namespace SkyCD.Plugin.Runtime.Factories;

/// <summary>Exposes the host's network availability signal to the plugin transport.</summary>
public interface IPluginNetworkAvailability
{
    bool IsOnline { get; }
}
