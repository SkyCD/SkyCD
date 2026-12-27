using System.Collections.Generic;

namespace SkyCD.Documents;

/// <summary>Known executable and installer MIME types.</summary>
public static class ExecutableMimeTypeCatalog
{
    /// <summary>Executable and installer MIME types.</summary>
    public static IReadOnlyList<string> ExecutableMimeTypes { get; } =
    [
        "application/x-msdownload",
        "application/x-msdos-program",
        "application/vnd.microsoft.portable-executable",
        "application/x-executable",
        "application/x-sharedlib",
        "application/x-mach-binary",
        "application/vnd.android.package-archive",
        "application/vnd.debian.binary-package",
        "application/x-rpm"
    ];
}
