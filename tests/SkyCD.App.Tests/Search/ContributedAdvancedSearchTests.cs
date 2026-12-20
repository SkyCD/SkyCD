using System;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.Core.Catalog;
using System.Collections.Generic;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Search;
using SkyCD.Presentation.ViewModels;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class ContributedAdvancedSearchTests
{
    private static readonly ContributedSearchFieldDefinition Loaned =
        new(new TestDetailsColumn("plugin.loaned", "Loaned", (comparison, term) => comparison switch
        {
            CatalogComparisonMethod.Equals => item => (string?)item.Properties["Borrower"] == term,
            CatalogComparisonMethod.EndsWith => item => ((string?)item.Properties["Borrower"])!.EndsWith(term, StringComparison.OrdinalIgnoreCase),
            _ => null
        })
        { SupportedExpressions = [CatalogComparisonMethod.Equals, CatalogComparisonMethod.EndsWith] },
            document => CatalogItemProjection.Read(document));

    private static readonly ContributedSearchFieldDefinition Returned =
        new(new TestDetailsColumn("plugin.returned", "Returned", (comparison, _) => comparison switch
        {
            CatalogComparisonMethod.IsPresent => item => item.Properties.ContainsKey("ReturnedAt"),
            CatalogComparisonMethod.IsMissing => item => !item.Properties.ContainsKey("ReturnedAt"),
            _ => null
        })
        { SupportedExpressions = [CatalogComparisonMethod.IsPresent, CatalogComparisonMethod.IsMissing] },
            document => CatalogItemProjection.Read(document));

    private static readonly CatalogSearchIndex Index = CreateIndex();

    [Fact]
    public void Presence_field_matches_present_and_missing_entries()
    {
        Assert.Equal(["returned"], Ids(Presence(Returned.Key, AdvancedCatalogOperator.IsPresent)));
        Assert.Equal(["active"], Ids(Presence(Returned.Key, AdvancedCatalogOperator.IsMissing)));
    }

    [Fact]
    public void Value_field_applies_the_plugin_filter_expression()
    {
        Assert.Equal(["active"], Ids(Text(Loaned.Key, AdvancedCatalogOperator.Equals, "Alice")));
        Assert.Equal(["returned"], Ids(Text(Loaned.Key, AdvancedCatalogOperator.Equals, "Bob")));
        Assert.Equal(["returned"], Ids(Text(Loaned.Key, AdvancedCatalogOperator.EndsWith, "ob")));
    }

    [Fact]
    public void Unsupported_comparison_matches_no_entries()
    {
        Assert.Empty(Ids(Text(Returned.Key, AdvancedCatalogOperator.Contains, "2024")));
    }

    [Fact]
    public void Unknown_contribution_matches_only_missing()
    {
        Assert.Empty(Ids(Presence("plugin.unknown", AdvancedCatalogOperator.IsPresent)));
        Assert.Equal(["active", "returned"], Ids(Presence("plugin.unknown", AdvancedCatalogOperator.IsMissing)));
    }

    private static IEnumerable<string> Ids(IReadOnlyList<CatalogFindResult> results)
    {
        foreach (var result in results)
        {
            yield return result.Document.Id;
        }
    }

    private static IReadOnlyList<CatalogFindResult> Presence(string key, AdvancedCatalogOperator op) =>
        AdvancedCatalogSearchService.Search(
            Index,
            Query(new AdvancedCatalogPredicate { Field = AdvancedCatalogField.Contributed, Operator = op, Key = key }),
            contributedFields: [Loaned, Returned]);

    private static IReadOnlyList<CatalogFindResult> Text(string key, AdvancedCatalogOperator op, string value) =>
        AdvancedCatalogSearchService.Search(
            Index,
            Query(new AdvancedCatalogPredicate
            {
                Field = AdvancedCatalogField.Contributed,
                Operator = op,
                Key = key,
                Value = value
            }),
            contributedFields: [Loaned, Returned]);

    private static AdvancedCatalogQuery Query(AdvancedCatalogPredicate predicate) => new()
    {
        Root = new CatalogQueryGroup { Predicates = [predicate] }
    };

    private static CatalogSearchIndex CreateIndex()
    {
        var index = new CatalogSearchIndex();
        index.Rebuild(
        [
            new CatalogDocument
            {
                Id = "active",
                Name = "Active item",
                Type = CatalogDocumentType.File,
                Properties = new PropertiesCollection { ["Borrower"] = "Alice" }
            },
            new CatalogDocument
            {
                Id = "returned",
                Name = "Returned item",
                Type = CatalogDocumentType.File,
                Properties = new PropertiesCollection
                {
                    ["Borrower"] = "Bob",
                    ["ReturnedAt"] = "2024-05-01"
                }
            }
        ]);
        return index;
    }
}
