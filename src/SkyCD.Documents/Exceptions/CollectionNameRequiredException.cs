using System;

namespace SkyCD.Documents.Exceptions;

public sealed class CollectionNameRequiredException()
    : InvalidOperationException("A collection name is required.")
{
}
