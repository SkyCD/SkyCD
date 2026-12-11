using KnownPropertyKeys = SkyCD.SDK.Capabilities.Properties.KnownPropertyKeys;
using System.Collections.Generic;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.MediaCache;
using SkyCD.SDK.Capabilities.Media;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class MediaMimeTypePersistenceTests
{
    [Fact]
    public void DetectionReplacesAGenericContentTypeAndKeepsTheResolvedType()
    {
        var entry = FileEntry("photo", "IMG_0001.bin");
        entry.Properties[KnownPropertyKeys.MimeType] = "application/octet-stream";

        MediaMetadataService.ApplyDetectedMimeType(entry, [Detection("image/png")]);

        Assert.Equal("image/png", entry.Properties[KnownPropertyKeys.MimeType]);
        Assert.Equal("image/png", FileMimeTypeResolver.Resolve(entry));
    }

    [Fact]
    public void DetectionFillsAnAbsentContentType()
    {
        var entry = FileEntry("scan", "scan");

        MediaMetadataService.ApplyDetectedMimeType(entry, [Detection("application/pdf")]);

        Assert.Equal("application/pdf", entry.Properties[KnownPropertyKeys.MimeType]);
    }

    [Fact]
    public void DetectionNeverOverwritesASpecificContentType()
    {
        var entry = FileEntry("document", "document");
        entry.Properties[KnownPropertyKeys.MimeType] = "application/pdf";

        MediaMetadataService.ApplyDetectedMimeType(entry, [Detection("application/zip")]);

        Assert.Equal("application/pdf", entry.Properties[KnownPropertyKeys.MimeType]);
    }

    [Fact]
    public void DetectionKeepsTheTypeWhenDetectorsDisagree()
    {
        var entry = FileEntry("ambiguous", "blob");
        entry.Properties[KnownPropertyKeys.MimeType] = "application/octet-stream";

        MediaMetadataService.ApplyDetectedMimeType(entry,
            [Detection("image/png"), Detection("image/jpeg")]);

        Assert.Equal("application/octet-stream", entry.Properties[KnownPropertyKeys.MimeType]);
    }

    [Fact]
    public void DetectionIgnoresValuesWithoutTheDeclaredSchemaField()
    {
        var entry = FileEntry("undeclared", "blob");

        MediaMetadataService.ApplyDetectedMimeType(entry, [Detection("image/png", declaresField: false)]);

        Assert.False(entry.Properties.ContainsKey(KnownPropertyKeys.MimeType));
    }

    [Fact]
    public void DetectionLeavesFoldersUntouched()
    {
        var entry = new CatalogDocument { Id = "folder", Name = "folder", Type = CatalogDocumentType.Folder };

        MediaMetadataService.ApplyDetectedMimeType(entry, [Detection("image/png")]);

        Assert.False(entry.Properties.ContainsKey(KnownPropertyKeys.MimeType));
    }

    [Fact]
    public void ResolverPrefersTheStoredMimeTypeAndFallsBackToTheExtension()
    {
        var generic = FileEntry("generic", "photo.png");
        generic.Properties[KnownPropertyKeys.MimeType] = "image/webp";
        Assert.Equal("image/webp", FileMimeTypeResolver.Resolve(generic));

        var specific = FileEntry("specific", "photo.png");
        specific.Properties[KnownPropertyKeys.MimeType] = "application/pdf";
        Assert.Equal("application/pdf", FileMimeTypeResolver.Resolve(specific));

        var byExtension = FileEntry("extension", "photo.png");
        byExtension.Properties[KnownPropertyKeys.MimeType] = "application/octet-stream";
        Assert.Equal("image/png", FileMimeTypeResolver.Resolve(byExtension));
    }

    private static CatalogDocument FileEntry(string id, string name) =>
        new() { Id = id, Name = name, Type = CatalogDocumentType.File, Size = 12 };

    private static MediaCacheRecord Detection(string mimeType, bool declaresField = true) => new()
    {
        Id = "record",
        EntryId = "entry",
        PluginId = "skycd.metadata-mime-type",
        PluginVersion = "1.0.0",
        Capability = "SkyCD.Plugin.Metadata.MimeTypeDetect.MimeTypeMetadataPlugin",
        SchemaId = "skycd.file.mime-type",
        SchemaVersion = 1,
        State = MediaCacheRecordState.Captured,
        SchemaFields = declaresField ? [new MediaMetadataFieldRecord
        {
            Key = KnownPropertyKeys.MimeType,
            Type = CachedMetadataType.Text
        }] : new List<MediaMetadataFieldRecord>(),
        Metadata =
        [
            new MediaMetadataValueRecord { Key = KnownPropertyKeys.MimeType, Type = CachedMetadataType.Text, Text = mimeType }
        ]
    };
}
