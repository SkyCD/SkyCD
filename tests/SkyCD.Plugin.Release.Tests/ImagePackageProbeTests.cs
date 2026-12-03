using SkyCD.Image.PackageProbe;
using System.IO.Compression;
using Xunit;

namespace SkyCD.Plugin.Release.Tests;

public sealed class ImagePackageProbeTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("image-probe-tests-").FullName;

    [Fact]
    public void MissingOrAmbiguousEntryFails()
    {
        Assert.Throws<InvalidDataException>(() => ImagePackageProbe.FindEntry(root));
        var first = Path.Combine(root, ImagePackageProbe.PluginId + ".dll");
        File.WriteAllText(first, "entry");
        Assert.Throws<InvalidDataException>(() => ImagePackageProbe.FindEntry(root));
        File.WriteAllText(Path.ChangeExtension(first, ".deps.json"), "{}");
        Assert.Equal(first, ImagePackageProbe.FindEntry(root));
        var duplicate = Directory.CreateDirectory(Path.Combine(root, "duplicate")).FullName;
        File.Copy(first, Path.Combine(duplicate, Path.GetFileName(first)));
        Assert.Throws<InvalidDataException>(() => ImagePackageProbe.FindEntry(root));
    }

    [Fact]
    public void MissingAndOutsideNativeDependenciesCannotFallBack()
    {
        // A real managed entry lets AssemblyDependencyResolver initialize on every OS.
        var context = new ImagePackageProbe.InstalledContext(typeof(ImagePackageProbe).Assembly.Location);
        Assert.Throws<DllNotFoundException>(() => context.ResolveNativePath("libSkiaSharp"));
        Assert.Contains("Native dependency libSkiaSharp", context.DependencyFailure);
        Assert.Contains("manifest-declared path", context.DependencyFailure);
        Assert.Throws<FileNotFoundException>(() => context.LoadFromAssemblyName(new System.Reflection.AssemblyName("Missing.Image.Managed.Dependency")));
        Assert.Throws<DllNotFoundException>(() => context.RequireInstalledPath(null));
        Assert.Throws<DllNotFoundException>(() => context.RequireInstalledPath(Path.Combine(root, "libSkiaSharp.dll")));
        var installed = Path.Combine(Path.GetDirectoryName(typeof(ImagePackageProbe).Assembly.Location)!, "runtimes", "win-x64", "native", "libSkiaSharp.dll");
        Assert.Equal(installed, context.RequireInstalledPath(installed));
    }

    [Theory]
    [InlineData("kernel32")]
    [InlineData("Kernel32.dll")]
    [InlineData("KERNEL32.DLL")]
    public void Kernel32UsesOnlyAbsoluteWindowsSystemDirectory(string name)
    {
        Assert.True(ImagePackageProbe.InstalledContext.IsWindowsSystemLibrary(name));
        var context = new ImagePackageProbe.InstalledContext(typeof(ImagePackageProbe).Assembly.Location);
        if (OperatingSystem.IsWindows())
        {
            var path = context.ResolveNativePath(name);
            Assert.Equal(Path.Combine(Environment.SystemDirectory, "kernel32.dll"), path);
            Assert.True(Path.IsPathFullyQualified(path));
            var handle = System.Runtime.InteropServices.NativeLibrary.Load(path);
            System.Runtime.InteropServices.NativeLibrary.Free(handle);
        }
        else
            Assert.Throws<DllNotFoundException>(() => context.ResolveNativePath(name));
    }

    [Theory]
    [InlineData("libSkiaSharp")]
    [InlineData("libSkiaSharp.dll")]
    [InlineData("SkiaSharp")]
    [InlineData("../Kernel32.dll")]
    [InlineData("C:/Windows/System32/Kernel32.dll")]
    [InlineData("Kernel32.dll/../libSkiaSharp.dll")]
    [InlineData("user32.dll")]
    public void PackagedDependenciesAndPathsNeverReceiveSystemFallback(string name)
    {
        Assert.False(ImagePackageProbe.InstalledContext.IsWindowsSystemLibrary(name));
        var context = new ImagePackageProbe.InstalledContext(typeof(ImagePackageProbe).Assembly.Location);
        Assert.Throws<DllNotFoundException>(() => context.ResolveNativePath(name));
    }

    [Theory]
    [InlineData(0xc0)]
    [InlineData(0xc1)]
    [InlineData(0xc2)]
    public void JpegDimensionsComeFromFrameAfterMetadata(int marker)
    {
        byte[] bytes = [0xff, 0xd8, 0xff, 0xe0, 0, 4, 9, 9, 0xff, (byte)marker, 0, 8, 8, 0, 180, 1, 64, 1];
        Assert.Equal((320, 180), ImagePackageProbe.JpegDimensions(bytes));
    }

    [Theory]
    [InlineData("")]
    [InlineData("FFD8FFDA0008")]
    [InlineData("FFD8FFC000FFFF")]
    [InlineData("FFD8FFC0000200")]
    [InlineData("FFD8FFFF")]
    public void InvalidJpegFailsClosed(string hex) =>
        Assert.Throws<InvalidDataException>(() => ImagePackageProbe.JpegDimensions(Convert.FromHexString(hex)));

    [Theory]
    [InlineData("")]
    [InlineData("metadata")]
    [InlineData("mime")]
    [InlineData("empty")]
    [InlineData("dimensions")]
    [InlineData("different")]
    public async Task InstalledDllBehaviorIsRequiredWithoutRepositoryTests(string defect)
    {
        var package = Path.Combine(root, ImagePackageProbe.PluginId + ".1.2.3.nupkg");
        using (var archive = ZipFile.Open(package, ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(archive.CreateEntry("Image.nuspec").Open()))
                writer.Write($"<package><metadata><id>{ImagePackageProbe.PluginId}</id><version>1.2.3</version></metadata></package>");
            archive.CreateEntryFromFile(Path.Combine(AppContext.BaseDirectory, "image-probe-fixture", "SkyCD.Image.ProbeFixture.dll"), "lib/net10.0/" + ImagePackageProbe.PluginId + ".dll");
            using var deps = new StreamWriter(archive.CreateEntry("lib/net10.0/" + ImagePackageProbe.PluginId + ".deps.json").Open());
            deps.Write(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "image-probe-fixture", "SkyCD.Image.ProbeFixture.deps.json")));
        }
        Environment.SetEnvironmentVariable("SKYCD_PROBE_TEST_DEFECT", defect);
        try
        {
            if (defect.Length == 0)
                await ImagePackageProbe.RunAsync(package);
            else
            {
                var error = await Assert.ThrowsAnyAsync<Exception>(() => ImagePackageProbe.RunAsync(package));
                if (defect == "empty")
                    Assert.Contains("Installed .svg preview returned 0 artifacts", error.Message);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("SKYCD_PROBE_TEST_DEFECT", null);
        }
    }

    public void Dispose() => Directory.Delete(root, true);
}
