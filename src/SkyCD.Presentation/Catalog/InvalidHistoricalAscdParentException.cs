using System;

namespace SkyCD.Presentation.Catalog;

internal sealed class InvalidHistoricalAscdParentException(string entryId, string parentId, string reason)
    : Exception($"Historical ASCD entry '{entryId}' cannot use parent '{parentId}': {reason}.")
{
    internal string EntryId { get; } = entryId;
    internal string ParentId { get; } = parentId;
    internal string Reason { get; } = reason;

    internal const string Missing = "the parent entry is missing";
    internal const string NotContainer = "the parent is a network resource and cannot contain children";
    internal const string PathConflict = "the full path identifies a different recorded parent";
    internal const string Cycle = "the parent links form a cycle";
}
