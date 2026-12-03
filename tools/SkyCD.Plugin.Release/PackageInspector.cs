using System.IO.Compression;
using SkyCD.PackagePaths;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;

namespace SkyCD.Plugin.Release;

public static class PackageInspector
{
    public static string Digest(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public static void Inspect(string path, string expectedId, string expectedVersion)
    {
        if (Path.GetFileName(path) != $"{expectedId}.{expectedVersion}.nupkg")
            throw new InvalidDataException("The package filename does not match its release identity.");
        if (new FileInfo(path).Length > 320 * ReleaseOptions.MiB)
            throw new InvalidDataException("The package exceeds the marketplace download limit.");
        using var archive = ZipFile.OpenRead(path);
        if (archive.Entries.Count > 4096)
            throw new InvalidDataException("The package exceeds the marketplace entry count limit.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long expanded = 0;
        foreach (var entry in archive.Entries)
        {
            if (!PackageEntryPath.TryNormalize(entry.FullName, out var name, out var safe, PackageEntryPath.PackageRules) || !safe)
                throw new InvalidDataException("The package contains an unsafe entry path.");
            if (!names.Add(name))
                throw new InvalidDataException("The package contains duplicate ZIP entries.");
            RejectDuplicatedNativeDirectories(name, entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'));
            if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                throw new InvalidDataException("The package contains a symbolic link.");
            expanded += entry.Length;
            if (expanded > 640 * ReleaseOptions.MiB || entry.Length > 128 * ReleaseOptions.MiB)
                throw new InvalidDataException("The package exceeds marketplace extraction limits.");
        }
        var manifests = archive.Entries.Where(entry => entry.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase) && !entry.FullName.Contains('/') && !entry.FullName.Contains('\\')).ToArray();
        if (manifests.Length != 1 || manifests[0].Length > ReleaseOptions.MiB)
            throw new InvalidDataException("The package must contain one bounded NuGet manifest.");
        using (var stream = manifests[0].Open())
        using (var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = ReleaseOptions.MiB }))
        {
            var root = XDocument.Load(reader).Root;
            var metadata = root?.Elements().SingleOrDefault(element => element.Name.LocalName == "metadata");
            string? Field(string key) => metadata?.Elements().SingleOrDefault(element => element.Name.LocalName == key)?.Value;
            if (Field("id") != expectedId || Field("version") != expectedVersion)
                throw new InvalidDataException("The NuGet manifest does not match its release identity.");
        }
        long actualExpanded = 0;
        foreach (var entry in archive.Entries)
        {
            using var stream = entry.Open();
            var (checksum, length) = PackageCrc32.Read(stream, 128 * ReleaseOptions.MiB);
            actualExpanded += length;
            if (length != entry.Length || checksum != entry.Crc32 || actualExpanded > 640 * ReleaseOptions.MiB)
                throw new InvalidDataException("The package failed ZIP integrity verification.");
        }
    }

    private static void RejectDuplicatedNativeDirectories(string name, bool directory)
    {
        var segments = name.Split('/');
        for (var index = 0; index + 4 < segments.Length; index++)
        {
            if (segments[index].Equals("runtimes", StringComparison.OrdinalIgnoreCase)
                && segments[index + 2].Equals("native", StringComparison.OrdinalIgnoreCase)
                && segments[index + 3].Equals(segments[index + 1], StringComparison.OrdinalIgnoreCase)
                && segments[index + 4].Equals("native", StringComparison.OrdinalIgnoreCase)
                && (index + 5 < segments.Length || directory))
                throw new InvalidDataException($"The package contains a duplicated RID/native directory: '{name}'.");
        }
    }
}
