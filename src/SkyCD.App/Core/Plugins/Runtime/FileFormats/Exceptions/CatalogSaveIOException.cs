using System;
using SkyCD.IO.FileSystem.Exceptions;

namespace SkyCD.Core.Plugins.Runtime.FileFormats.Exceptions;

/// <summary>
/// Saving failed because the destination folder denied an operation. Carries the folder — never the
/// internal temporary file name — so the host can explain the failure and offer a way forward.
/// </summary>
public sealed class CatalogSaveIOException(string directoryPath, Exception? innerException = null)
    : FileSystemWriteException(directoryPath, innerException)
{
    /// <summary>Folder that denied the write; user-facing messages name this, never a temp file.</summary>
    public string DirectoryPath => Path;
}
