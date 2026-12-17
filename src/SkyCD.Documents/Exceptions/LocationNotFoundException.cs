using System;

namespace SkyCD.Documents.Exceptions;

public sealed class LocationNotFoundException(string locationId)
    : InvalidOperationException($"Location '{locationId}' does not exist.")
{
    public string LocationId { get; } = locationId;
}
