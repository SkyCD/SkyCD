using System;
using System.Diagnostics.CodeAnalysis;

namespace SkyCD.FileFormats;

internal static class LegacyImportPathIdentity
{
    internal static bool TryGetHttpsUri(string path, [NotNullWhen(true)] out Uri? uri) =>
        Uri.TryCreate(path, UriKind.Absolute, out uri) &&
        uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    internal static string[] SplitFileSystemPath(string path) => path.Replace('\\', '/')
        .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    internal static string Fold(string name) => name.ToLowerInvariant();
}
