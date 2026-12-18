using System;
using SkyCD.SDK.Capabilities.Catalog;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using IconifyBundle;
using SkyCD.Database.CouchbaseLite.Attributes;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Documents.Repository;
using SkyCD.Text.Formatting;

namespace SkyCD.Documents;

[CouchbaseDocument("catalog", repositoryType: typeof(CatalogDocumentRepository))]
public sealed class CatalogDocument
{
    public const string CaptureFolderIconGlyph = "capture-folder";
    public const string InstallerIconGlyph = "installer";
    public const string PdfDocumentIconGlyph = "pdf-document";

    public static Icon CaptureFolderArtwork => Twemoji.Camera;

    [Id] public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    [ParentId] public string? ParentId { get; init; }

    /// <summary>The source parent of a detached entry in a temporary output catalog.</summary>
    public string? OriginalParentId { get; init; }

    public CatalogDocumentType Type { get; init; } = CatalogDocumentType.File;

    public long Size { get; init; }

    public long ChildrenCount { get; init; }

    public CatalogContentsState ContentsState { get; init; } = CatalogContentsState.Known;

    public string? Status { get; set; }

    /// <summary>A status name read from ASCD that has no matching local definition.</summary>
    public string? UnresolvedAscdStatus { get; set; }

    public CatalogDocument()
    {
    }

    private CatalogDocument(bool skipPropertyHydration)
    {
        this.skipPropertyHydration = skipPropertyHydration;
    }

    private readonly bool skipPropertyHydration;
    private PropertiesCollection properties = new();

    public PropertiesCollection Properties
    {
        get => properties;
        init
        {
            properties = value;
            if (!skipPropertyHydration)
            {
                HydrateProperties();
                ReadStoredImage(KnownPropertyKeys.Thumbnail);
                ReadStoredImage(KnownPropertyKeys.CoverImage);
            }
        }
    }

    private void HydrateProperties()
    {
        foreach (var key in properties.Keys.ToArray())
        {
            if (!properties.TryGetValue(key, out var raw))
            {
                continue;
            }

            var result = CatalogPropertyModelRegistry.Hydrate(key, raw);
            switch (result.Outcome)
            {
                case CatalogPropertyModelRegistry.HydrationOutcome.Hydrated:
                    properties.SetHydratedValue(key, result.Value, result.HasBaseline, result.Baseline);
                    break;
                case CatalogPropertyModelRegistry.HydrationOutcome.Malformed:
                    properties.MarkMalformed(key);
                    break;
            }
        }
    }

    private void ReadStoredImage(string key)
    {
        if (!properties.TryGetValue(key, out var raw)) return;
        if (raw is System.Collections.Generic.IList<object?> storedBytes)
        {
            var decoded = new byte[storedBytes.Count];
            for (var index = 0; index < decoded.Length; index++)
            {
                var value = storedBytes[index] switch
                {
                    byte item => item,
                    int item => item,
                    long item => item,
                    _ => -1L
                };
                if (value is < byte.MinValue or > byte.MaxValue) return;
                decoded[index] = (byte)value;
            }

            properties[key] = decoded;
            return;
        }

        var encoded = raw switch
        {
            string text => text,
            JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
            _ => null
        };
        if (string.IsNullOrEmpty(encoded) || encoded.Length % 4 != 0) return;

        var bytes = new byte[encoded.Length / 4 * 3];
        if (System.Convert.TryFromBase64String(encoded, bytes, out var written))
        {
            properties[key] = bytes.AsSpan(0, written).ToArray();
        }
    }

    /// <summary>
    /// Returns a copy with a different name. The document is immutable, and the resolved location and
    /// feature decoration projections are carried over so a rename does not drop them in the same session.
    /// </summary>
    public CatalogDocument WithName(string name) => CopyWith(name, new PropertiesCollection(Properties));

    /// <summary>Returns a copy carrying the replacement properties and the current presentation projections.</summary>
    public CatalogDocument WithProperties(PropertiesCollection properties) => CopyWith(Name, properties);

    /// <summary>
    /// Returns a copy carrying a storage-ready property graph without rehydrating registered models.
    /// Used when writing serialized or protected properties to the catalog repository.
    /// </summary>
    public CatalogDocument WithStorageProperties(PropertiesCollection properties) =>
        CopyWith(Name, properties, hydrateProperties: false);

    /// <summary>Returns a copy carrying replacement catalog status fields and the current presentation projections.</summary>
    public CatalogDocument WithStatus(string? status, string? unresolvedAscdStatus) =>
        CopyWith(Name, new PropertiesCollection(Properties), status, unresolvedAscdStatus, replaceStatus: true);

    private CatalogDocument CopyWith(
        string name,
        PropertiesCollection properties,
        string? status = null,
        string? unresolvedAscdStatus = null,
        bool replaceStatus = false,
        long? size = null,
        long? childrenCount = null,
        bool hydrateProperties = true) => new(skipPropertyHydration: !hydrateProperties)
        {
            Id = Id,
            Name = name,
            ParentId = ParentId,
            OriginalParentId = OriginalParentId,
            Type = Type,
            Size = size ?? Size,
            ChildrenCount = childrenCount ?? ChildrenCount,
            ContentsState = ContentsState,
            Status = replaceStatus ? status : Status,
            UnresolvedAscdStatus = replaceStatus ? unresolvedAscdStatus : UnresolvedAscdStatus,
            Properties = properties,
            ProjectedLocation = ProjectedLocation,
            displayName = displayName,
            badgeText = badgeText,
            badgeIcon = badgeIcon,
            badgeTooltip = badgeTooltip,
            badgeAttention = badgeAttention
        };

    private string? displayName;

    /// <summary>
    /// Name shown in the browser when a plugin captured a preferred title (for example a comic series).
    /// Computed by the browser projection and never serialized, so the catalogued file name — which merges,
    /// renames and deletions rely on — is untouched.
    /// </summary>
    public string DisplayName => displayName ?? Name;

    public void SetDisplayName(string? name) =>
        displayName = string.IsNullOrWhiteSpace(name) || string.Equals(name, Name, System.StringComparison.Ordinal)
            ? null
            : name;

    private string? badgeText;
    private string? badgeIcon;
    private string? badgeTooltip;
    private bool badgeAttention;

    /// <summary>
    /// Short badge text projected from an enabled feature plugin, or null when the entry has none.
    /// Computed at projection time and never serialized.
    /// </summary>
    [CouchbaseTransient]
    public string? BadgeText => badgeText;

    /// <summary>Optional badge glyph projected from a feature plugin.</summary>
    [CouchbaseTransient]
    public string? BadgeIcon => badgeIcon;

    /// <summary>Optional badge tooltip projected from a feature plugin.</summary>
    [CouchbaseTransient]
    public string? BadgeTooltip => badgeTooltip;

    /// <summary>Whether the projected badge asks for attention (for example an overdue state).</summary>
    [CouchbaseTransient]
    public bool BadgeAttention => badgeAttention;

    /// <summary>Sets the feature-plugin decoration shown on this entry. Pass nulls to clear it.</summary>
    public void SetDecoration(string? text, string? icon, string? tooltip, bool attention)
    {
        badgeText = text;
        badgeIcon = icon;
        badgeTooltip = tooltip;
        badgeAttention = attention;
    }

    [CouchbaseTransient]
    public ItemLocation? ProjectedLocation { get; private set; }

    /// <summary>
    /// Resolved physical storage location name, projected from the assigned location id. Persisted
    /// assignments live in <c>Properties["item_location"]</c> and are inherited from ancestors, so this
    /// value is computed at projection time and is never serialized.
    /// </summary>
    public string Location => ProjectedLocation?.Name ?? string.Empty;

    public bool HasLocation => !string.IsNullOrEmpty(ProjectedLocation?.Name);

    public void SetProjectedLocation(ItemLocation? location) => ProjectedLocation = location;

    public string DisplayType => Type.ToDisplayName();

    /// <summary>
    /// Property key that marks a stored size as unknown. Importers that cannot read a size, and manually
    /// created entries that have never been scanned, write <c>false</c> so the surfaces can leave the size
    /// empty instead of presenting the default zero as a real total.
    /// </summary>
    public const string SizeKnownPropertyKey = "SizeKnown";

    public bool HasKnownSize => !Properties.TryGetValue(SizeKnownPropertyKey, out var value) ||
                                !bool.TryParse(value?.ToString(), out var known) || known;

    public string DisplaySize => HasKnownSize ? SizeFormatting.FormatBytes(Size, "0.##") : string.Empty;

    /// <summary>
    /// Returns a copy carrying a maintained size. A known size drops the unknown marker, because the stored
    /// total now describes the entry; an unknown size keeps it and leaves the last stored value untouched so
    /// nothing is silently zeroed.
    /// </summary>
    public CatalogDocument WithSize(long size, bool sizeKnown) => WithSize(size, sizeKnown, ChildrenCount);

    public CatalogDocument WithSize(long size, bool sizeKnown, long childrenCount)
    {
        var properties = new PropertiesCollection(Properties);
        if (sizeKnown)
        {
            properties.Remove(SizeKnownPropertyKey);
        }
        else
        {
            properties[SizeKnownPropertyKey] = false;
        }

        return CopyWith(Name, properties, size: size, childrenCount: childrenCount);
    }

    public string IconGlyph => ResolveIconGlyph();

    private string ResolveIconGlyph()
    {
        if (Properties.TryGetValue(KnownPropertyKeys.Icon, out var iconValue) && iconValue is not null)
        {
            if (iconValue is byte[] bytes)
            {
                return $"data:image/x-icon;base64,{System.Convert.ToBase64String(bytes)}";
            }

            var iconStr = iconValue.ToString()?.Trim();
            if (!string.IsNullOrWhiteSpace(iconStr))
            {
                return iconStr;
            }
        }

        if (Type == CatalogDocumentType.File)
        {
            var ext = System.IO.Path.GetExtension(Name);
            if (!string.IsNullOrWhiteSpace(ext))
            {
                var extension = ext.TrimStart('.').ToLowerInvariant();
                return $"ext:{extension}";
            }
        }

        return Type.ResolveIconGlyph();
    }
}
