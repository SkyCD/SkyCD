using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Database.CouchbaseLite.Repository;

namespace SkyCD.Documents.Repository;

public sealed class ScanExclusionRuleDocumentRepository : RepositoryBase<ScanExclusionRuleDocument>
{
    public IReadOnlyList<ScanExclusionRuleDocument> CreateDefaultEntries()
    {
        return WellKnownScanExclusions.GetDefaultExclusionRules();
    }

    public void EnsureDefaultRules() =>
        OptionsListPersistence.EnsureDefaults(this, () => ReplaceAll(CreateDefaultEntries()));

    public IReadOnlyList<ScanExclusionRuleDocument> GetOrdered()
    {
        return GetAll()
            .Where(static rule => !string.IsNullOrWhiteSpace(rule.Pattern))
            .OrderBy(static rule => rule.IsInclude)
            .ThenBy(static rule => rule.Pattern, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public void ReplaceAll(IEnumerable<ScanExclusionRuleDocument> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

        var index = 0;
        var replacements = rules
            .Where(static rule => !string.IsNullOrWhiteSpace(rule.Pattern))
            .Select(rule => new ScanExclusionRuleDocument
            {
                Id = string.IsNullOrWhiteSpace(rule.Id) ? $"scan-rule-{index++:D4}" : rule.Id,
                Pattern = rule.Pattern.Trim(),
                EntryType = rule.EntryType is "File" or "Folder" or "Both" ? rule.EntryType : "Both",
                IsInclude = rule.IsInclude
            })
            .ToArray();
        OptionsListPersistence.ReplaceAll(this, replacements, static entry => entry.Id);
    }
}
