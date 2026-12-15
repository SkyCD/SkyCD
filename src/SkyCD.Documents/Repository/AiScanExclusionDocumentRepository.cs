using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Database.CouchbaseLite.Repository;

namespace SkyCD.Documents.Repository;

public sealed class AiScanExclusionDocumentRepository : RepositoryBase<AiScanExclusionDocument>
{
    public IReadOnlyList<AiScanExclusionDocument> CreateDefaultEntries()
    {
        return WellKnownAiScanExclusions.GetDefaultExcludedMimeTypes()
            .Select((mimeType, index) => new AiScanExclusionDocument
            {
                Id = $"ai-mime-exclusion-{index:D4}",
                MimeType = mimeType
            })
            .ToArray();
    }

    public void EnsureDefaultEntries() =>
        OptionsListPersistence.EnsureDefaults(this, () => ReplaceAll(CreateDefaultEntries()));

    public IReadOnlyList<AiScanExclusionDocument> GetOrdered()
    {
        return GetAll()
            .Where(static entry => !string.IsNullOrWhiteSpace(entry.MimeType))
            .OrderBy(static entry => entry.MimeType, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public void ReplaceAll(IEnumerable<AiScanExclusionDocument> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var index = 0;
        var replacements = entries
            .Where(static entry => !string.IsNullOrWhiteSpace(entry.MimeType))
            .Select(entry => new AiScanExclusionDocument
            {
                Id = string.IsNullOrWhiteSpace(entry.Id) ? $"ai-mime-exclusion-{index++:D4}" : entry.Id,
                MimeType = entry.MimeType.Trim()
            })
            .ToArray();
        OptionsListPersistence.ReplaceAll(this, replacements, static entry => entry.Id);
    }
}
