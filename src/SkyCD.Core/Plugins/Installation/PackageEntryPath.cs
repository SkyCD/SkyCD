using SkyCD.IO.FileSystem.Enums;
using SkyCD.IO.FileSystem.Results;
using FsPath = SkyCD.IO.FileSystem.Path;

namespace SkyCD.Core.Plugins.Installation;

internal static class PackageEntryPath
{
    private const EntryPathRules Rules =
        EntryPathRules.SkipCurrentDirectorySegments | EntryPathRules.RejectControlCharacters;

    internal static SafeEntryNameResult TryNormalize(string? raw)
    {
        var (success, normalized) = FsPath.TryNormalizeSafeEntryName(raw, Rules);
        return new(success, success ? normalized : string.Empty);
    }

    internal static PathResolutionResult TryResolveUnderRoot(string root, string normalized) =>
        FsPath.TryResolveUnderRoot(root, normalized);
}
