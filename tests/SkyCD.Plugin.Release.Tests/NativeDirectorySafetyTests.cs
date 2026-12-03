using System.IO.Compression;
using SkyCD.Plugin.Release;
using Xunit;

namespace SkyCD.Plugin.Release.Tests;

public sealed class NativeDirectorySafetyTests
{
    [Theory]
    [InlineData("lib/net10.0/runtimes/linux-x64/native/linux-x64/native/libSkiaSharp.so")]
    [InlineData("runtimes/win-arm64/native/win-arm64/native/SQLite.Interop.dll")]
    [InlineData("lib/net10.0/runtimes/osx-arm64/native/osx-arm64/native/")]
    [InlineData("lib/net10.0/RUNTIMES/linux-musl-x64/NATIVE/LINUX-MUSL-X64/native/library.so")]
    [InlineData("lib\\net10.0\\runtimes\\linux-x64\\native\\linux-x64\\native\\library.so")]
    public void RepeatedRidNativeDirectoriesAreRejectedForAnyPlugin(string entry)
    {
        Inspect(entry, path =>
        {
            var error = Assert.Throws<InvalidDataException>(() => PackageInspector.Inspect(path, "Example.Plugin", "1.2.3"));
            Assert.Contains("duplicated RID/native directory", error.Message);
            Assert.Contains("runtimes", error.Message, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Theory]
    [InlineData("lib/net10.0/runtimes/linux-x64/native/libSkiaSharp.so")]
    [InlineData("runtimes/win-x64/native/SQLite.Interop.dll")]
    [InlineData("runtimes/linux-x64/lib/net10.0/Example.dll")]
    [InlineData("docs/native/native/readme.txt")]
    [InlineData("docs/linux-x64/native/linux-x64/native/readme.txt")]
    [InlineData("runtimes/linux-x64/native/win-x64/native/readme.txt")]
    [InlineData("runtimes/linux-x64/native/linux-x64/native-tools/readme.txt")]
    [InlineData("runtimes/linux-x64/native/linux-x64/native.txt")]
    [InlineData("runtimes/linux-x64/native/linux-x64/native")]
    public void NormalNativeAssetsAndSimilarNamesRemainValid(string entry) =>
        Inspect(entry, path => PackageInspector.Inspect(path, "Example.Plugin", "1.2.3"));

    private static void Inspect(string entry, Action<string> assertion)
    {
        var root = Directory.CreateTempSubdirectory("release-native-directory-");
        try
        {
            var path = Path.Combine(root.FullName, "Example.Plugin.1.2.3.nupkg");
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("Example.Plugin.nuspec").Open()))
                    writer.Write("<package><metadata><id>Example.Plugin</id><version>1.2.3</version></metadata></package>");
                archive.CreateEntry(entry);
            }
            assertion(path);
        }
        finally
        {
            root.Delete(true);
        }
    }
}
