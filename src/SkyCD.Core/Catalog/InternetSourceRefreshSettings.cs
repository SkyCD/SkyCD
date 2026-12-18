using System;
using System.Collections.Generic;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Core.Catalog;

public static class InternetSourceRefreshSettings
{
    public const string EnabledKey = "InternetSourceKeepUpdated";
    public const string IntervalKey = "InternetSourceSyncMinutes";
    public const string AddressKey = "InternetSourceAddress";
    public const string OwnerKey = "InternetSourceRootId";
    public const string EntryNameKey = "InternetSourceEntryName";
    public const string AnonymousKey = "InternetSourceAnonymous";
    public const string LastAttemptKey = "InternetSourceLastSyncAttempt";
    public const string ErrorKey = "InternetSourceSyncError";
    internal const string FilePathKey = "skycd.internet_source_file_path";
    public const string ProtectedCredentialReferenceKey = "skycd.internet_source_credential_reference";
    public const string PluginManagedCredentialsKey = "skycd.internet_source_plugin_credentials";
    public const string EncryptedConnectionKey = "skycd.internet_source_encrypted_connection";
    public const int DefaultIntervalMinutes = 60;
    public const decimal MaximumIntervalMinutes = 10080;

    public static bool IsEncryptedConnectionKey(string key) =>
        key.Equals(EncryptedConnectionKey, StringComparison.OrdinalIgnoreCase);

    internal static bool IsCredentialStorageProperty(string key) =>
        IsEncryptedConnectionKey(key) ||
        // Plugin session fields stay hidden even when the plugin is absent.
        (key.StartsWith("skycd.", StringComparison.OrdinalIgnoreCase) &&
         key.EndsWith("_session", StringComparison.OrdinalIgnoreCase)) ||
        key.Equals(ProtectedCredentialReferenceKey, StringComparison.OrdinalIgnoreCase);

    public static bool TryReadEncryptedConnection(IReadOnlyDictionary<string, object?> properties, out object? value) =>
        properties.TryGetValue(EncryptedConnectionKey, out value);

    public static object? ReadEncryptedConnection(IReadOnlyDictionary<string, object?> properties) =>
        TryReadEncryptedConnection(properties, out var value) ? value : null;

    public static bool SupportsRefresh(CatalogDocument document) =>
        ReadAddress(document) is not null;

    public static string? ReadAddress(CatalogDocument document)
    {
        if (document.Type != CatalogDocumentType.NetworkFolder)
        {
            return null;
        }

        return document.Properties.TryGetValue(AddressKey, out var address) ? address as string : null;
    }

    internal const string LiveAutomaticSyncKey = LiveSourceRefreshSettings.AutomaticRefreshProperty;

    internal static bool IsLiveSyncFolder(CatalogDocument document) =>
        document.Type == CatalogDocumentType.Folder &&
        document.Properties.ContainsKey(CatalogRecordProjection.SourceTypeProperty) &&
        document.Properties.ContainsKey(LiveAutomaticSyncKey);

    internal static bool IsLiveSyncEnabled(IReadOnlyDictionary<string, object?> properties) =>
        LiveSourceRefreshSettings.IsEnabled(properties);

    public static bool IsEnabled(CatalogDocument document) =>
        ReadBoolean(document, EnabledKey) ?? false;

    public static bool UsesPluginCredentials(CatalogDocument document) =>
        ReadBoolean(document, PluginManagedCredentialsKey) == true;

    public static bool IsAnonymous(CatalogDocument document) =>
        ReadBoolean(document, AnonymousKey) ?? false;

    private static bool? ReadBoolean(CatalogDocument document, string key) =>
        document.Properties.GetValueOrDefault(key) switch
        {
            bool enabled => enabled,
            string text when bool.TryParse(text, out var enabled) => enabled,
            _ => null
        };

    public static int ReadInterval(CatalogDocument document) =>
        document.Properties.TryGetValue(IntervalKey, out var value) &&
        int.TryParse(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture), out var minutes) &&
        minutes >= 1 && minutes <= MaximumIntervalMinutes ? minutes : DefaultIntervalMinutes;

    public static bool IsDue(CatalogDocument document, DateTimeOffset now)
    {
        if (!SupportsRefresh(document) || !IsEnabled(document))
        {
            return false;
        }

        document.Properties.TryGetValue(LastAttemptKey, out var attempt);
        var lastAttempt = DateTimeOffset.TryParse(attempt as string, out var timestamp)
            ? timestamp
            : (DateTimeOffset?)null;
        return lastAttempt is null || now - lastAttempt >= TimeSpan.FromMinutes(ReadInterval(document));
    }
}
