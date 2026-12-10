using FsPath = SkyCD.IO.FileSystem.Path;
using EntryPathRules = SkyCD.IO.FileSystem.EntryPathRules;

namespace SkyCD.Core.Plugins.Installation;

internal static class PackageEntryPath
{
    private const EntryPathRules Rules =
        EntryPathRules.SkipCurrentDirectorySegments | EntryPathRules.RejectControlCharacters;

    internal static bool TryNormalize(string? raw, out string normalized)
    {
        if (FsPath.TryNormalizeSafeEntryName(raw, out normalized, Rules))
        {
            return true;
        }

        normalized = string.Empty;
        return false;
    }

    internal static bool TryResolveUnderRoot(string root, string normalized, out string fullPath) =>
        FsPath.TryResolveUnderRoot(root, normalized, out fullPath);
}
