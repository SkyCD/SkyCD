using System;
using SkyCD.IO.FileSystem.Enums;
using SkyCD.IO.FileSystem.Exceptions;
using FsPath = SkyCD.IO.FileSystem.Path;

namespace SkyCD.Plugin.Runtime.Installation;

internal static class PluginPackageEntryNames
{
    private const EntryPathRules Rules =
        EntryPathRules.SkipCurrentDirectorySegments | EntryPathRules.RejectControlCharacters;

    internal static string? NormalizeOrNull(string? raw)
    {
        try
        {
            return FsPath.NormalizeSafeEntryName(raw, Rules);
        }
        catch (Exception exception) when (exception is EmptyEntryNameException or UnsafeEntryNameException)
        {
            return null;
        }
    }
}
