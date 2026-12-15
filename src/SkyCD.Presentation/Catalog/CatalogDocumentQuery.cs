using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using Couchbase.Lite;
using Couchbase.Lite.Query;
using SkyCD.Presentation.Exceptions;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Services;

namespace SkyCD.Presentation.Catalog;

internal sealed record CatalogDocumentQuery(CatalogSnapshotReader Reader) : ICatalogDocumentQuery
{
    private Expression<Func<CatalogRecord, bool>>[] Filters { get; init; } = [];
    private string[] SortKeys { get; init; } = [];
    private long Offset { get; init; }
    private int? Limit { get; init; }

    public ICatalogDocumentQuery Where(Expression<Func<CatalogRecord, bool>> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        RequireBeforePaging();
        return this with { Filters = [.. Filters, predicate] };
    }

    public ICatalogDocumentQuery OrderBy<TKey>(Expression<Func<CatalogRecord, TKey>> keySelector) =>
        Order(keySelector, descending: false, secondary: false);

    public ICatalogDocumentQuery OrderByDescending<TKey>(Expression<Func<CatalogRecord, TKey>> keySelector) =>
        Order(keySelector, descending: true, secondary: false);

    public ICatalogDocumentQuery ThenBy<TKey>(Expression<Func<CatalogRecord, TKey>> keySelector) =>
        Order(keySelector, descending: false, secondary: true);

    public ICatalogDocumentQuery ThenByDescending<TKey>(Expression<Func<CatalogRecord, TKey>> keySelector) =>
        Order(keySelector, descending: true, secondary: true);

    public ICatalogDocumentQuery Skip(int count)
    {
        count = Math.Max(0, count);
        return Limit is { } limit
            ? this with { Offset = Offset + Math.Min(limit, count), Limit = Math.Max(0, limit - count) }
            : this with { Offset = Offset + count };
    }

    public ICatalogDocumentQuery Take(int count) =>
        this with { Limit = Math.Min(Limit ?? int.MaxValue, Math.Max(0, count)) };

    public Task<IReadOnlyList<CatalogRecord>> ToListAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var translation = new CatalogQueryTranslation();
        var filters = string.Join(" AND ", Filters.Select(translation.TranslateFilter));
        var where = Filters.Length == 0 ? string.Empty : $" WHERE {filters}";
        var order = string.Join(", ", SortKeys.Append("META(doc).id ASC"));
        var paging = "";
        if (Limit is { } limit)
        {
            translation.Parameters.SetInt("pageSize", limit);
            paging = " LIMIT $pageSize";
        }

        if (Offset > 0)
        {
            translation.Parameters.SetLong("pageStart", Offset);
            paging += " OFFSET $pageStart";
        }

        return Reader.ReadQueryAsync(collection => CreateQuery(collection, where, order, paging, translation.Parameters),
            cancellationToken);
    }

    private static IQuery CreateQuery(Collection collection, string where, string order, string paging, Parameters parameters)
    {
        var scope = QuoteIdentifier(collection.Scope.Name);
        var name = QuoteIdentifier(collection.Name);
        var query = collection.Database.CreateQuery(
            $"SELECT META(doc).id AS id FROM {scope}.{name} AS doc{where} ORDER BY {order}{paging}");
        query.Parameters = parameters;
        return query;
    }

    private static string QuoteIdentifier(string value) => "`" + value.Replace("`", "``", StringComparison.Ordinal) + "`";

    private CatalogDocumentQuery Order(LambdaExpression selector, bool descending, bool secondary)
    {
        ArgumentNullException.ThrowIfNull(selector);
        RequireBeforePaging();
        if (secondary && SortKeys.Length == 0)
        {
            throw new UnsupportedCatalogQueryException("ThenBy without a primary sort key");
        }

        var key = CatalogQueryTranslation.TranslateSort(selector) + (descending ? " DESC" : " ASC");
        return this with { SortKeys = secondary ? [.. SortKeys, key] : [key] };
    }

    private void RequireBeforePaging()
    {
        if (Offset > 0 || Limit.HasValue)
        {
            throw new UnsupportedCatalogQueryException("filtering or sorting after paging");
        }
    }
}
