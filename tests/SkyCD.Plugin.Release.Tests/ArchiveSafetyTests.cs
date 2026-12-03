using System.IO.Compression;
using SkyCD.Plugin.Release;
using Xunit;

namespace SkyCD.Plugin.Release.Tests;

public sealed class ArchiveSafetyTests
{
    [Theory]
    [InlineData("case")]
    [InlineData("normalized")]
    [InlineData("symlink")]
    [InlineData("entries")]
    [InlineData("control")]
    public void InstallerUnsafeArchivesFail(string scenario)
    {
        var root = Directory.CreateTempSubdirectory("release-archive-");
        try
        {
            var path = Path.Combine(root.FullName, "Example.Plugin.1.2.3.nupkg");
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("Example.Plugin.nuspec").Open()))
                    writer.Write("<package><metadata><id>Example.Plugin</id><version>1.2.3</version></metadata></package>");
                archive.CreateEntry("lib/file.dll");
                switch (scenario)
                {
                    case "case": archive.CreateEntry("LIB/FILE.DLL"); break;
                    case "normalized": archive.CreateEntry("lib/./file.dll"); break;
                    case "symlink": archive.CreateEntry("link").ExternalAttributes = unchecked((int)0xA1FF0000); break;
                    case "control": archive.CreateEntry("lib/a\u0001.dll"); break;
                    case "entries":
                        for (var index = 0; index < 4095; index++)
                            archive.CreateEntry($"files/{index}");
                        break;
                }
            }
            Assert.Throws<InvalidDataException>(() => PackageInspector.Inspect(path, "Example.Plugin", "1.2.3"));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
