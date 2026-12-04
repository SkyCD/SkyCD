using System;

namespace SkyCD.Presentation.Catalog;

internal sealed class InvalidHistoricalAscdPathException(string path)
    : Exception($"Historical ASCD entry has neither a structured name nor a valid terminal path: '{path}'.")
{
    internal string EntryPath { get; } = path;
}
