using System;
using System.IO;

namespace SkyCD.App;

internal sealed class CatalogSaveStagingException(string directoryPath, Exception innerException)
    : IOException($"Cannot create a catalog save staging file in '{directoryPath}'.", innerException)
{
    internal string DirectoryPath { get; } = directoryPath;
}
