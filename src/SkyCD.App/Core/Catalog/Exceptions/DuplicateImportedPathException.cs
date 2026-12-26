using System;

namespace SkyCD.Core.Catalog.Exceptions;

internal sealed class DuplicateImportedPathException(string path)
    : Exception($"Imported path records resolve to the same entry: '{path}'.")
{
    internal string EntryPath { get; } = path;
}
