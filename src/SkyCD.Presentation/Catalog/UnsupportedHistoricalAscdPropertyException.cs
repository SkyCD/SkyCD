using System;

namespace SkyCD.Presentation.Catalog;

internal sealed class UnsupportedHistoricalAscdPropertyException(string name)
    : Exception($"The historical ASCD property '{name}' cannot be represented without data loss.")
{
    internal string PropertyName { get; } = name;
}
