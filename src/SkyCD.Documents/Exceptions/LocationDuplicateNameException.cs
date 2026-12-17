using System;

namespace SkyCD.Documents.Exceptions;

public sealed class LocationDuplicateNameException(string name)
    : InvalidOperationException($"A location named '{name}' already exists. Location names are unique ignoring case.")
{
    public string Name { get; } = name;
}
