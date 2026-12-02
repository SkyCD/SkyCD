namespace SkyCD.UI.Configuration;

/// <summary>Lets a configuration view commit a prepared value that lives outside the plugin settings store.</summary>
public interface IDeferredPluginSettings
{
    /// <summary>Lower values commit first so catalog edits can follow other settings writes.</summary>
    int CommitOrder => 0;

    /// <summary>Commits the prepared value and returns an inline error message on failure.</summary>
    string? CommitPreparedSettings();
}
