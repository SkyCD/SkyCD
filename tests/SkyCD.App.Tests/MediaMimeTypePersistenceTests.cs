using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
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

        MediaMetadataService.ApplyDetectedMimeType(entry, entry.Properties, ["image/png"]);

        Assert.Equal("image/png", entry.Properties[KnownPropertyKeys.MimeType]);
        Assert.Equal("image/png", FileMimeTypeResolver.Resolve(entry));
    }

    [Fact]
    public void DetectionFillsAnAbsentContentType()
    {
        var entry = FileEntry("scan", "scan");

        MediaMetadataService.ApplyDetectedMimeType(entry, entry.Properties, ["application/pdf"]);

        Assert.Equal("application/pdf", entry.Properties[KnownPropertyKeys.MimeType]);
    }

    [Fact]
    public void DetectionNeverOverwritesASpecificContentType()
    {
        var entry = FileEntry("document", "document");
        entry.Properties[KnownPropertyKeys.MimeType] = "application/pdf";

        MediaMetadataService.ApplyDetectedMimeType(entry, entry.Properties, ["application/zip"]);

        Assert.Equal("application/pdf", entry.Properties[KnownPropertyKeys.MimeType]);
    }

    [Fact]
    public void DetectionKeepsTheTypeWhenDetectorsDisagree()
    {
        var entry = FileEntry("ambiguous", "blob");
        entry.Properties[KnownPropertyKeys.MimeType] = "application/octet-stream";

        MediaMetadataService.ApplyDetectedMimeType(entry, entry.Properties, ["image/png", "image/jpeg"]);

        Assert.Equal("application/octet-stream", entry.Properties[KnownPropertyKeys.MimeType]);
    }

    [Fact]
    public void DetectionLeavesFoldersUntouched()
    {
        var entry = new CatalogDocument { Id = "folder", Name = "folder", Type = CatalogDocumentType.Folder };

        MediaMetadataService.ApplyDetectedMimeType(entry, entry.Properties, ["image/png"]);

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
}
