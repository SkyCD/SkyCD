using System;

namespace SkyCD.App;

internal sealed class DuplicateHistoricalAscdPathException(string path)
    : Exception($"Historical ASCD path records resolve to the same entry: '{path}'.")
{
    internal string EntryPath { get; } = path;
}
