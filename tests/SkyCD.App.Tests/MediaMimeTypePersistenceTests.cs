using System.Collections.Generic;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.MediaCache;
using SkyCD.SDK.Capabilities.Media;
using Xunit;

namespace SkyCD.App.Tests;

[Trait("HostPlugin", "SkyCD.Plugin.Metadata.MimeTypeDetect")]
public sealed class MediaMimeTypePersistenceTests
{
    [Fact]
    public void DetectionReplacesAGenericContentTypeAndKeepsTheResolvedType()
    {
        var entry = FileEntry("photo", "IMG_0001.bin");
        entry.Properties["ContentType"] = "application/octet-stream";

        MediaMetadataService.ApplyDetectedMimeType(entry, [Detection("image/png")]);

        Assert.Equal("image/png", entry.Properties["ContentType"]);
        Assert.Equal("image/png", entry.Properties[FileMimeTypeResolver.PropertyKey]);
        Assert.Equal("image/png", FileMimeTypeResolver.Resolve(entry));
    }

    [Fact]
    public void DetectionFillsAnAbsentContentType()
    {
        var entry = FileEntry("scan", "scan");

        MediaMetadataService.ApplyDetectedMimeType(entry, [Detection("application/pdf")]);

        Assert.Equal("application/pdf", entry.Properties["ContentType"]);
        Assert.Equal("application/pdf", entry.Properties[FileMimeTypeResolver.PropertyKey]);
    }

    [Fact]
    public void DetectionNeverOverwritesASpecificContentType()
    {
        var entry = FileEntry("document", "document");
        entry.Properties["ContentType"] = "application/pdf";

        MediaMetadataService.ApplyDetectedMimeType(entry, [Detection("application/zip")]);

        Assert.Equal("application/pdf", entry.Properties["ContentType"]);
        Assert.False(entry.Properties.ContainsKey(FileMimeTypeResolver.PropertyKey));
    }

    [Fact]
    public void DetectionKeepsTheTypeWhenDetectorsDisagree()
    {
        var entry = FileEntry("ambiguous", "blob");
        entry.Properties["ContentType"] = "application/octet-stream";

        MediaMetadataService.ApplyDetectedMimeType(entry,
            [Detection("image/png"), Detection("image/jpeg")]);

        Assert.Equal("application/octet-stream", entry.Properties["ContentType"]);
        Assert.False(entry.Properties.ContainsKey(FileMimeTypeResolver.PropertyKey));
    }

    [Fact]
    public void DetectionIgnoresValuesWithoutTheDeclaredSchemaField()
    {
        var entry = FileEntry("undeclared", "blob");

        MediaMetadataService.ApplyDetectedMimeType(entry, [Detection("image/png", declaresField: false)]);

        Assert.False(entry.Properties.ContainsKey("ContentType"));
        Assert.False(entry.Properties.ContainsKey(FileMimeTypeResolver.PropertyKey));
    }

    [Fact]
    public void DetectionLeavesFoldersUntouched()
    {
        var entry = new CatalogDocument { Id = "folder", Name = "folder", Type = CatalogDocumentType.Folder };

        MediaMetadataService.ApplyDetectedMimeType(entry, [Detection("image/png")]);

        Assert.False(entry.Properties.ContainsKey("ContentType"));
        Assert.False(entry.Properties.ContainsKey(FileMimeTypeResolver.PropertyKey));
    }

    [Fact]
    public void ResolverPrefersASpecificContentTypeThenTheDetectedTypeThenTheExtension()
    {
        var generic = FileEntry("generic", "photo.png");
        generic.Properties["ContentType"] = "application/octet-stream";
        generic.Properties[FileMimeTypeResolver.PropertyKey] = "image/webp";
        Assert.Equal("image/webp", FileMimeTypeResolver.Resolve(generic));

        var specific = FileEntry("specific", "photo.png");
        specific.Properties["ContentType"] = "application/pdf";
        specific.Properties[FileMimeTypeResolver.PropertyKey] = "image/webp";
        Assert.Equal("application/pdf", FileMimeTypeResolver.Resolve(specific));

        var byExtension = FileEntry("extension", "photo.png");
        byExtension.Properties[FileMimeTypeResolver.PropertyKey] = "application/octet-stream";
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
            Key = "MimeType",
            Type = MediaMetadataType.Text
        }] : new List<MediaMetadataFieldRecord>(),
        Metadata =
        [
            new MediaMetadataValueRecord { Key = "MimeType", Type = MediaMetadataType.Text, Text = mimeType }
        ]
    };
}
