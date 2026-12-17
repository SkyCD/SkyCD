using System;

namespace SkyCD.Documents.Exceptions;

public sealed class CollectionDuplicateNameException(string name)
    : InvalidOperationException($"A collection named '{name}' already exists.")
{
    public string Name { get; } = name;
}
