using System;
using System.Collections.Generic;
using System.Linq;
using Couchbase.Lite;
using Couchbase.Lite.Query;
using SkyCD.Database.CouchbaseLite;
using SkyCD.Database.CouchbaseLite.Repository;
using SkyCD.Plugin.Runtime.Marketplace.Documents;

namespace SkyCD.Plugin.Runtime.Marketplace.Repositories;

public sealed class MarketplacePackageSearchRepository : RepositoryBase<MarketplacePackageSearchDocument>
{
    public override void Initialize(Type documentType, string collectionName, Collection collection)
    {
        base.Initialize(documentType, collectionName, collection);
        DatabaseGate.Run(collection.Database, () => collection.CreateIndex("marketplace_search_manifest",
            IndexBuilder.ValueIndex(ValueIndexItem.Property(nameof(MarketplacePackageSearchDocument.ManifestId)))));
    }

    public IReadOnlyList<string> GetDocumentIds(string manifestId) => DatabaseGate.Run(Collection.Database, () =>
    {
        using var query = QueryBuilder
            .Select(SelectResult.Expression(Meta.ID))
            .From(DataSource.Collection(Collection))
            .Where(Expression.Property(nameof(MarketplacePackageSearchDocument.ManifestId))
                .EqualTo(Expression.Parameter("manifestId")));
        query.Parameters = new Parameters().SetString("manifestId", manifestId);
        using var rows = query.Execute();
        return rows.Select(row => row.GetString("id")).OfType<string>().ToArray();
    });

    public IReadOnlySet<(Uri SourceUri, string PackageId)> Search(string term, string unknownPublisher) =>
        DatabaseGate.Run(Collection.Database, () =>
        {
            var needle = Expression.Parameter("term");
            var publisher = Expression.Property(nameof(MarketplacePackageSearchDocument.Publisher));
            var matchesPublisher = Function.Contains(Function.Lower(publisher), needle);
            if (unknownPublisher.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                matchesPublisher = matchesPublisher.Or(publisher.IsNotValued());
            }

            using var query = QueryBuilder
                .Select(SelectResult.Property(nameof(MarketplacePackageSearchDocument.SourceUrl)),
                    SelectResult.Property(nameof(MarketplacePackageSearchDocument.PackageId)))
                .From(DataSource.Collection(Collection))
                .Where(Matches(nameof(MarketplacePackageSearchDocument.DisplayName))
                    .Or(Matches(nameof(MarketplacePackageSearchDocument.PackageId)))
                    .Or(Matches(nameof(MarketplacePackageSearchDocument.SourceHost)))
                    .Or(matchesPublisher));
            query.Parameters = new Parameters().SetString("term", term.ToLowerInvariant());
            using var rows = query.Execute();
            return rows.Select(row => (new Uri(row.GetString(nameof(MarketplacePackageSearchDocument.SourceUrl))!),
                row.GetString(nameof(MarketplacePackageSearchDocument.PackageId))!)).ToHashSet();

            IExpression Matches(string property) => Function.Contains(Function.Lower(Expression.Property(property)), needle);
        });
}
