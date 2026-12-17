using System;

namespace SkyCD.Documents.Exceptions;

public sealed class TagNotFoundException(string tagId)
    : InvalidOperationException($"Tag '{tagId}' does not exist.")
{
    public string TagId { get; } = tagId;
}
