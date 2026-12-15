using System;
using System.Threading.Tasks;
using SkyCD.IO.FileSystem;

namespace SkyCD.App;

internal static class ElevatedCatalogSave
{
    internal const string Command = "--commit-elevated-catalog-save";

    internal static bool IsSupported =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || OperatingSystem.IsLinux();

    internal static Task<bool> CommitAsync(string stagedFile, string destination) =>
        AuthorizedFile.ReplaceFileWithAuthorizationAsync(stagedFile, destination, Command, typeof(Program).Assembly.Location);

    internal static int Commit(string stagedFile, string destination) =>
        AuthorizedFile.ReplaceFileWithAuthorizationAsync(stagedFile, destination).GetAwaiter().GetResult() ? 0 : 1;
}
