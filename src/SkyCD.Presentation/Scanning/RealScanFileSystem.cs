using System;
using System.Collections.Generic;
using System.IO;

namespace SkyCD.Presentation.Scanning;

public sealed class RealScanFileSystem : IScanFileSystem
{
    public bool DirectoryExists(string path) =>
        !string.IsNullOrWhiteSpace(path) && Directory.Exists(path);

    public ScanFileSystemEntry GetDirectoryEntry(string path)
    {
        var info = new DirectoryInfo(path);
        return ToEntry(info, isDirectory: true, length: 0);
    }

    public IEnumerable<ScanFileSystemEntry> EnumerateFiles(string path)
    {
        foreach (var file in new DirectoryInfo(path).EnumerateFiles())
        {
            yield return ToEntry(file, isDirectory: false, length: SafeLength(file));
        }
    }

    public IEnumerable<ScanFileSystemEntry> EnumerateDirectories(string path) =>
        EnumerateDirectories(GetDirectoryEntry(path));

    public IEnumerable<ScanFileSystemEntry> EnumerateDirectories(ScanFileSystemEntry parent)
    {
        foreach (var directory in new DirectoryInfo(parent.FullPath).EnumerateDirectories())
        {
            yield return ToEntry(directory, isDirectory: true, length: 0, parent.VisitedIdentity);
        }
    }

    private static long SafeLength(FileInfo file)
    {
        try
        {
            return file.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static ScanFileSystemEntry ToEntry(
        FileSystemInfo info, bool isDirectory, long length, string? parentIdentity = null)
    {
        var attributes = ReadAttributes(info);
        var isLink = (attributes & FileAttributes.ReparsePoint) != 0;
        return new ScanFileSystemEntry(
            FullPath: info.FullName,
            Name: info.Name,
            IsDirectory: isDirectory,
            Length: length,
            Attributes: attributes,
            CreationTime: SafeTime(() => info.CreationTime),
            LastAccessTime: SafeTime(() => info.LastAccessTime),
            LastWriteTime: SafeTime(() => info.LastWriteTime),
            IsLinkOrReparsePoint: isLink,
            VisitedIdentity: info is DirectoryInfo directory
                ? ResolveDirectoryIdentity(directory, parentIdentity, isLink)
                : ResolveVisitedIdentity(info, isLink),
            IsReadOnly: !isDirectory && info is FileInfo fileInfo && fileInfo.IsReadOnly);
    }

    private static DateTime SafeTime(Func<DateTime> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }

    private static FileAttributes ReadAttributes(FileSystemInfo info)
    {
        try
        {
            return info.Attributes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return FileAttributes.Normal;
        }
    }

    public static string ResolveVisitedIdentity(FileSystemInfo info, bool isLinkOrReparsePoint)
    {
        if (info is DirectoryInfo directory)
        {
            return ResolveDirectoryIdentity(directory, parentIdentity: null, isLinkOrReparsePoint);
        }

        var target = isLinkOrReparsePoint ? ResolveLinkTarget(info) : null;
        return NormalizeIdentity(target?.FullName ?? info.FullName);
    }

    private static string ResolveDirectoryIdentity(
        DirectoryInfo directory, string? parentIdentity = null, bool? isLink = null,
        HashSet<string>? resolvingLinks = null)
    {
        if (parentIdentity is null)
        {
            if (directory.Parent is not { } parent) return NormalizeIdentity(directory.FullName);
            parentIdentity = ResolveDirectoryIdentity(parent, resolvingLinks: resolvingLinks);
        }

        // Ordinary children inherit the physical parent path without issuing another filesystem lookup.
        var path = Path.Combine(parentIdentity, directory.Name);
        if (isLink == false) return path;

        var physicalEntry = new DirectoryInfo(path);
        if (isLink is null && (ReadAttributes(physicalEntry) & FileAttributes.ReparsePoint) == 0) return path;

        resolvingLinks ??= new HashSet<string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        if (!resolvingLinks.Add(path)) return path;
        try
        {
            // A link's final target can itself be beneath a linked ancestor.
            return ResolveLinkTarget(physicalEntry) is DirectoryInfo target
                ? ResolveDirectoryIdentity(target, resolvingLinks: resolvingLinks)
                : path;
        }
        finally
        {
            resolvingLinks.Remove(path);
        }
    }

    private static FileSystemInfo? ResolveLinkTarget(FileSystemInfo info)
    {
        try
        {
            return info.ResolveLinkTarget(returnFinalTarget: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    public static string NormalizeIdentity(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
