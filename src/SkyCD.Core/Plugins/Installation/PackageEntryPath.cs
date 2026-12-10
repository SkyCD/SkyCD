using FsPath = SkyCD.IO.FileSystem.Path;
using EntryPathRules = SkyCD.IO.FileSystem.EntryPathRules;

namespace SkyCD.Core.Plugins.Installation;

internal static class PackageEntryPath
{
    private const EntryPathRules Rules =
        EntryPathRules.SkipCurrentDirectorySegments | EntryPathRules.RejectControlCharacters;

    internal static bool TryNormalize(string? raw, out string normalized) =>
        FsPath.TryNormalizeSafeEntryName(raw, out normalized, Rules);

    internal static bool TryResolveUnderRoot(string root, string normalized, out string fullPath) =>
        FsPath.TryResolveUnderRoot(root, normalized, out fullPath);
}
