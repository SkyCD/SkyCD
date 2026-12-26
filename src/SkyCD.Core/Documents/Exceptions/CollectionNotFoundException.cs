using System;

namespace SkyCD.Documents.Exceptions;

public sealed class CollectionNotFoundException(string collectionId)
    : InvalidOperationException($"Collection '{collectionId}' does not exist.")
{
    public string CollectionId { get; } = collectionId;
}
