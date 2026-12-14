using System;
using System.Collections.Generic;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Catalog;

namespace SkyCD.Presentation.Scanning;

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
    // Retain support for account metadata stored in older catalogs.
    internal const string LegacyAccountProviderKey = "AccountProvider";
    internal const string LegacyAccountIdentifierKey = "AccountKey";
    private const string LegacyAccountConnectedKey = "AccountConnected";
    private const string LegacyAccountLastSyncKey = "AccountLastSync";
    private const string LegacyEncryptedConnectionKey = "SkyCD.InternetSource.EncryptedConnection";
    public const int DefaultIntervalMinutes = 60;
    public const decimal MaximumIntervalMinutes = 10080;

    public static bool IsEncryptedConnectionKey(string key) =>
        key.Equals(EncryptedConnectionKey, StringComparison.OrdinalIgnoreCase) ||
        key.Equals(LegacyEncryptedConnectionKey, StringComparison.OrdinalIgnoreCase);

    internal static bool IsCredentialStorageProperty(string key) =>
        IsEncryptedConnectionKey(key) ||
        // Legacy plugin session fields stay hidden even when the plugin is absent.
        (key.StartsWith("skycd.", StringComparison.OrdinalIgnoreCase) &&
         key.EndsWith("_session", StringComparison.OrdinalIgnoreCase)) ||
        key.Equals(ProtectedCredentialReferenceKey, StringComparison.OrdinalIgnoreCase);

    public static bool TryReadEncryptedConnection(IReadOnlyDictionary<string, object?> properties, out object? value) =>
        properties.TryGetValue(EncryptedConnectionKey, out value) ||
        properties.TryGetValue(LegacyEncryptedConnectionKey, out value);

    public static object? ReadEncryptedConnection(IReadOnlyDictionary<string, object?> properties) =>
        TryReadEncryptedConnection(properties, out var value) ? value : null;

    internal static void NormalizeEncryptedConnection(IDictionary<string, object?> properties)
    {
        if (properties.Remove(LegacyEncryptedConnectionKey, out var value))
        {
            properties.TryAdd(EncryptedConnectionKey, value);
        }
    }

    public static bool IsAccount(CatalogDocument document) =>
        document.Type == CatalogDocumentType.Folder && IsAccountConnection(document);

    internal static bool IsAccountConnection(CatalogDocument document) =>
        document.Type is CatalogDocumentType.Folder or CatalogDocumentType.NetworkFolder &&
        document.Properties.TryGetValue(LegacyAccountProviderKey, out var provider) &&
        provider is string { Length: > 0 } &&
        document.Properties.TryGetValue(LegacyAccountIdentifierKey, out var account) &&
        account is string { Length: > 0 };

    public static bool SupportsRefresh(CatalogDocument document) =>
        IsAccount(document) || ReadAddress(document) is not null;

    public static string? ReadAddress(CatalogDocument document)
    {
        if (document.Type != CatalogDocumentType.NetworkFolder)
        {
            return null;
        }

        return document.Properties.TryGetValue(AddressKey, out var address) ? address as string : null;
    }

    internal const string LiveAutomaticSyncKey = "skycd.remote_sync_enabled";

    internal static bool IsLiveSyncFolder(CatalogDocument document) =>
        document.Type == CatalogDocumentType.Folder &&
        document.Properties.ContainsKey(CatalogRecordProjection.SourceTypeProperty) &&
        document.Properties.ContainsKey(LiveAutomaticSyncKey);

    internal static bool IsLiveSyncEnabled(IReadOnlyDictionary<string, object?> properties) =>
        properties.GetValueOrDefault(LiveAutomaticSyncKey) switch
        {
            true => true,
            string value when bool.TryParse(value, out var enabled) => enabled,
            _ => false,
        };

    public static bool IsEnabled(CatalogDocument document) =>
        ReadBoolean(document, EnabledKey) ?? IsAccountConnection(document);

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
        if (!SupportsRefresh(document) || !IsEnabled(document) ||
            UsesPluginCredentials(document) && Equals(document.Properties.GetValueOrDefault(LegacyAccountConnectedKey), false))
        {
            return false;
        }

        document.Properties.TryGetValue(LastAttemptKey, out var attempt);
        if (attempt is null && IsAccountConnection(document))
        {
            document.Properties.TryGetValue(LegacyAccountLastSyncKey, out attempt);
        }
        var lastAttempt = DateTimeOffset.TryParse(attempt as string, out var timestamp)
            ? timestamp
            : (DateTimeOffset?)null;
        return lastAttempt is null || now - lastAttempt >= TimeSpan.FromMinutes(ReadInterval(document));
    }
}
