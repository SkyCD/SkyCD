using System;

namespace SkyCD.Core.Catalog;

internal sealed class DuplicateCatalogEntryIdException(string id)
    : InvalidOperationException($"The catalog contains more than one entry with ID '{id}'.")
{
    internal string EntryId { get; } = id;
}
