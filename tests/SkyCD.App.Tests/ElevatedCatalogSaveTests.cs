using System.IO;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class ElevatedCatalogSaveTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Commit_ReplacesCatalogOnlyWhenStagedFileCanBeRead(bool stageCatalog)
    {
        var directory = Directory.CreateTempSubdirectory("skycd-save-test-");
        try
        {
            var target = Path.Combine(directory.FullName, "selected catalog.scd");
            var stagedFile = Path.Combine(directory.FullName, "staged.tmp");
            File.WriteAllText(target, "previous catalog");
            if (stageCatalog) File.WriteAllText(stagedFile, "new catalog");

            var result = ElevatedCatalogSave.Commit(stagedFile, target);

            Assert.Equal(stageCatalog ? 0 : 1, result);
            Assert.Equal(stageCatalog ? "new catalog" : "previous catalog", File.ReadAllText(target));
            Assert.Empty(directory.GetFiles(".skycd-*.tmp"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
