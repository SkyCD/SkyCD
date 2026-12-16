using System;

namespace SkyCD.Presentation.Search;

/// <summary>
/// A runtime-contributed search field. Presence-only fields supply no value selector and are
/// evaluated through <see cref="Matches"/>; fields with a selector expose their stored text
/// once per entry so text operators apply to it. Titles and keys come from the contributing plugin.
/// </summary>
public sealed record ContributedSearchFieldDefinition(
    string Key,
    string Title,
    Func<SkyCD.Documents.CatalogDocument, bool> Matches,
    Func<SkyCD.Documents.CatalogDocument, string?>? SelectValue = null);
