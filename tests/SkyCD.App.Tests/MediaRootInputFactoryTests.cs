using KnownPropertyKeys = SkyCD.SDK.Database.Catalog.Properties.KnownPropertyKeys;
using System.IO;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Scanning;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class MediaRootInputFactoryTests
{
    private static CatalogDocument Root(CatalogDocumentType type, PropertiesCollection? properties = null) => new()
    {
        Id = "root",
        Name = "Root",
        Type = type,
        Properties = properties ?? new PropertiesCollection()
    };

    [Fact]
    public void FileRoot_ProvidesSourceFileName()
    {
        var root = Root(CatalogDocumentType.File, new PropertiesCollection
        {
            [KnownPropertyKeys.FullName] = Path.Combine("media", "disc.iso")
        });

        var target = MediaRootInputFactory.FromCatalogRoot(root);

        Assert.Equal(Path.Combine("media", "disc.iso"), target.Path);
        Assert.Equal("disc.iso", target.FileName);
        Assert.Equal("Root", MediaRootInputFactory.GatheringProperties(root.Properties, root.Name)[KnownPropertyKeys.Name]);
    }

    [Fact]
    public void LocalFolderRoot_ProvidesPath()
    {
        var root = Root(CatalogDocumentType.Media, new PropertiesCollection
        {
            [KnownPropertyKeys.FullName] = @"C:\Media\Album"
        });

        var target = MediaRootInputFactory.FromCatalogRoot(root);

        Assert.Equal(@"C:\Media\Album", target.Path);
    }

    [Fact]
    public void UncFolderRoot_ProvidesPath()
    {
        var root = Root(CatalogDocumentType.Folder, new PropertiesCollection
        {
            [KnownPropertyKeys.FullName] = @"\\server\share\media"
        });

        var target = MediaRootInputFactory.FromCatalogRoot(root);

        Assert.Equal(@"\\server\share\media", target.Path);
    }

    [Fact]
    public void NetworkFolderRoot_ProvidesUrl()
    {
        var root = Root(CatalogDocumentType.NetworkFolder, new PropertiesCollection
        {
            ["URL"] = "sftp://example.com/media"
        });

        var target = MediaRootInputFactory.FromCatalogRoot(root);

        Assert.Equal("sftp://example.com/media", target.Path);
    }

    [Fact]
    public void NetworkResourceRoot_ProvidesUrl()
    {
        var root = Root(CatalogDocumentType.NetworkResource, new PropertiesCollection
        {
            ["URL"] = "https://example.com/catalog.ascd"
        });

        var target = MediaRootInputFactory.FromCatalogRoot(root);

        Assert.Equal("https://example.com/catalog.ascd", target.Path);
    }

    [Fact]
    public void DriveRoot_ProvidesRootDirectory()
    {
        var root = Root(CatalogDocumentType.Media, new PropertiesCollection
        {
            [KnownPropertyKeys.RootDirectory] = "E:\\",
            [KnownPropertyKeys.DriveType] = "Fixed"
        });

        var target = MediaRootInputFactory.FromCatalogRoot(root);

        Assert.Equal("E:\\", target.Path);
    }

    [Fact]
    public void OpticalDriveRoot_ProvidesSourceAddress()
    {
        var root = Root(CatalogDocumentType.Media, new PropertiesCollection
        {
            [KnownPropertyKeys.RootDirectory] = "E:\\",
            [KnownPropertyKeys.DriveType] = "CDRom"
        });

        var target = MediaRootInputFactory.FromCatalogRoot(root);

        Assert.Equal("E:\\", target.Path);
        Assert.Null(target.FileName);
    }

    [Fact]
    public void AddresslessFolder_HasNoPath()
    {
        var root = Root(CatalogDocumentType.Folder);

        var target = MediaRootInputFactory.FromCatalogRoot(root);

        Assert.Null(target.Path);
    }

    [Fact]
    public void GatheringProperties_PreserveTypedCatalogProperties()
    {
        var root = Root(CatalogDocumentType.Media, new PropertiesCollection
        {
            [KnownPropertyKeys.RootDirectory] = "E:\\",
            [KnownPropertyKeys.DriveType] = "Fixed",
            [KnownPropertyKeys.TotalSize] = 42L
        });

        var properties = MediaRootInputFactory.GatheringProperties(root.Properties, root.Name);

        Assert.Equal("Fixed", properties[KnownPropertyKeys.DriveType]);
        Assert.Equal(42L, properties[KnownPropertyKeys.TotalSize]);
    }

    [Fact]
    public void Drive_UsesSourceAddress()
    {
        var optical = new MediaDriveInfo("E:\\", "Disc", "E:\\", DriveType.CDRom, true, 0, 0, 700_000_000, "CDFS");
        var fixedDisk = new MediaDriveInfo("C:\\", "System", "C:\\", DriveType.Fixed, true, 0, 0, 500_000_000_000,
            "NTFS");

        Assert.Equal(optical.RootDirectory, MediaRootInputFactory.FromDrive(optical).Path);
        Assert.Equal(fixedDisk.RootDirectory, MediaRootInputFactory.FromDrive(fixedDisk).Path);
    }
}
