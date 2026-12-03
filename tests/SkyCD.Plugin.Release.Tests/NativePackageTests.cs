using System.IO.Compression;
using SkyCD.Plugin.Release;
using Xunit;

namespace SkyCD.Plugin.Release.Tests;

public sealed class NativePackageTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("native-package-tests-").FullName;

    private string Package(params (string Path, string Content)[] entries)
    {
        var path = Path.Combine(root, Guid.NewGuid() + ".nupkg");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var entry in entries)
        {
            using var writer = new StreamWriter(archive.CreateEntry(entry.Path).Open());
            writer.Write(entry.Content);
        }
        return path;
    }

    private const string Manifest = """
        {"runtimeTarget":{"name":"net10.0"},"targets":{"net10.0":{"Native/1":{"runtimeTargets":{"runtimes/win-x64/native/native.dll":{}}}}}}
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DependencyCheckUsesManifestRelativePayload(bool present)
    {
        var entries = new List<(string, string)> { ("lib/net10.0/Plugin.deps.json", Manifest) };
        entries.Add((present ? "lib/net10.0/runtimes/win-x64/native/native.dll" : "runtimes/win-x64/native/native.dll", "native"));
        var package = Package([.. entries]);
        if (present)
            NativePackageInspector.Inspect(package, "Plugin", "windows-x64-dependencies");
        else
            Assert.Throws<InvalidDataException>(() => NativePackageInspector.Inspect(package, "Plugin", "windows-x64-dependencies"));
    }

    [Fact]
    public void MissingOrAmbiguousDependencyManifestFails()
    {
        foreach (var package in new[] { Package(), Package(("lib/Plugin.deps.json", Manifest), ("other/Plugin.deps.json", Manifest)) })
            Assert.Throws<InvalidDataException>(() => NativePackageInspector.Inspect(package, "Plugin", "windows-x64-dependencies"));
    }

    [Fact]
    public void EmptyNativeDependencyListFails()
    {
        var package = Package(("lib/Plugin.deps.json", Manifest.Replace("win-x64", "linux-x64")));
        Assert.Throws<InvalidDataException>(() => NativePackageInspector.Inspect(package, "Plugin", "windows-x64-dependencies"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("duplicate")]
    [InlineData("wrong-path")]
    [InlineData("wrong-case")]
    public void VideoRequiresUniqueExactDecoderPaths(string defect)
    {
        var entries = new List<(string, string)>();
        foreach (var library in new[] { "OpenCvSharpExtern.dll", "opencv_videoio_ffmpeg4130_64.dll" })
            entries.Add(($"lib/net10.0/runtimes/win-x64/native/{library}", "native"));
        if (defect == "duplicate")
            entries.Add(("lib/OpenCvSharpExtern.dll", "native"));
        if (defect == "wrong-path")
            entries[0] = ("lib/OpenCvSharpExtern.dll", "native");
        if (defect == "wrong-case")
            entries[0] = (entries[0].Item1.ToLowerInvariant(), "native");
        var package = Package([.. entries]);
        if (defect.Length == 0)
            NativePackageInspector.Inspect(package, "Plugin", "video-windows-x64");
        else
            Assert.Throws<InvalidDataException>(() => NativePackageInspector.Inspect(package, "Plugin", "video-windows-x64"));
    }

    [Fact]
    public void UnknownModeFailsClosed() => Assert.Throws<InvalidDataException>(() => NativePackageInspector.Inspect("unused", "Plugin", "typo"));

    public void Dispose() => Directory.Delete(root, true);
}
