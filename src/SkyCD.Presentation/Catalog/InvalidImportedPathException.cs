using System;

namespace SkyCD.Presentation.Catalog;

internal sealed class InvalidImportedPathException(string path)
    : Exception($"Imported entry has neither a structured name nor a valid terminal path: '{path}'.")
{
    internal string EntryPath { get; } = path;
}
