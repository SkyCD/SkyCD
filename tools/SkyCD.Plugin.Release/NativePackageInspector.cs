using System.IO.Compression;
using System.Text.Json;

namespace SkyCD.Plugin.Release;

public static class NativePackageInspector
{
    public static void Inspect(string path, string packageId, string mode)
    {
        if (mode.Length == 0)
            return;
        if (mode is not ("windows-x64-dependencies" or "video-windows-x64"))
            throw new InvalidDataException("Unknown native package validation mode.");
        using var archive = ZipFile.OpenRead(path);
        if (mode == "video-windows-x64")
        {
            foreach (var library in new[] { "OpenCvSharpExtern.dll", "opencv_videoio_ffmpeg4130_64.dll" })
            {
                var entries = archive.Entries.Where(entry => entry.Name.Equals(library, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (entries.Length != 1 || entries[0].FullName != $"lib/net10.0/runtimes/win-x64/native/{library}")
                    throw new InvalidDataException("The package must contain exactly one decoder at its expected Windows x64 path.");
            }
            return;
        }
        var manifests = archive.Entries.Where(entry => entry.Name == packageId + ".deps.json").ToArray();
        if (manifests.Length != 1 || manifests[0].Length > ReleaseOptions.MiB)
            throw new InvalidDataException("The package must contain one bounded plugin dependency manifest.");
        var manifest = manifests[0];
        using var stream = manifest.Open();
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        var target = root.GetProperty("runtimeTarget").GetProperty("name").GetString()!;
        var prefix = manifest.FullName[..^manifest.Name.Length];
        var paths = root.GetProperty("targets").GetProperty(target).EnumerateObject()
            .SelectMany(library => library.Value.TryGetProperty("runtimeTargets", out var runtimes)
                ? runtimes.EnumerateObject().Select(runtime => runtime.Name) : [])
            .Where(name => name.StartsWith("runtimes/win-x64/native/", StringComparison.OrdinalIgnoreCase)
                && name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (paths.Length == 0)
            throw new InvalidDataException("No Windows x64 native DLLs found in the dependency manifest.");
        foreach (var native in paths)
        {
            if (archive.GetEntry(prefix + native) is null)
                throw new InvalidDataException("A Windows x64 native dependency is missing from the package.");
        }
    }
}
