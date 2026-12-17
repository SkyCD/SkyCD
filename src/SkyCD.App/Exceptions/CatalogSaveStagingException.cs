using System;
using System.IO;

namespace SkyCD.App.Exceptions;

internal sealed class CatalogSaveStagingException(
    string directoryPath, Exception innerException, IOException? destinationError = null)
    : IOException($"Cannot create a catalog save staging file in '{directoryPath}'.", innerException)
{
    internal string DirectoryPath { get; } = directoryPath;
    internal IOException? DestinationError { get; } = destinationError;
}
