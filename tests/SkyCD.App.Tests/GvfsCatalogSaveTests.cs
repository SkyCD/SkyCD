using System;
using System.IO;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class GvfsCatalogSaveTests
{
    [Fact]
    public void GetAdminUri_EscapesFileNameWithoutEscapingPathSeparators()
    {
        Assert.Equal("admin:///catalog%20folder/a%23b%3F%25.scd",
            GvfsCatalogSave.GetAdminUri("/catalog folder/a#b?%.scd"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Commit_WithGio_ReplacesFileOnlyAfterStagedContentCanBeRead(bool stageCatalog)
    {
        if (!OperatingSystem.IsLinux()) return;

        Gio.Module.Initialize();
        var directory = Directory.CreateTempSubdirectory("skycd-gio-test-");
        try
        {
            var target = Path.Combine(directory.FullName, "selected catalog.scd");
            var stagedFile = Path.Combine(directory.FullName, "staged.tmp");
            File.WriteAllText(target, "previous catalog");
            var targetUri = new Uri(target).AbsoluteUri;

            if (stageCatalog)
            {
                File.WriteAllText(stagedFile, "new catalog");
                Assert.True(GvfsCatalogSave.Commit(stagedFile, targetUri));
            }
            else
            {
                using var exception = Assert.Throws<GLib.GException>(() =>
                    GvfsCatalogSave.Commit(stagedFile, targetUri));
            }

            Assert.Equal(stageCatalog ? "new catalog" : "previous catalog", File.ReadAllText(target));
            Assert.Empty(directory.GetFiles(".skycd-*.tmp"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Commit_WhenDestinationIsADirectory_RemovesTemporaryFile()
    {
        if (!OperatingSystem.IsLinux()) return;

        Gio.Module.Initialize();
        var directory = Directory.CreateTempSubdirectory("skycd-gio-test-");
        try
        {
            var target = directory.CreateSubdirectory("catalog.scd");
            var stagedFile = Path.Combine(directory.FullName, "staged.tmp");
            File.WriteAllText(stagedFile, "new catalog");

            using var exception = Assert.Throws<GLib.GException>(() =>
                GvfsCatalogSave.Commit(stagedFile, new Uri(target.FullName).AbsoluteUri));

            Assert.True(Directory.Exists(target.FullName));
            Assert.Empty(directory.GetFiles(".skycd-*.tmp"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
