using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using Couchbase.Lite;
using IQuery = Couchbase.Lite.Query.IQuery;
using SkyCD.Presentation.Exceptions;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Models;

namespace SkyCD.Presentation.Catalog;

internal sealed class CatalogQueryPlan(Func<string, string> validateTextProperty, string defaultOrder, bool originalParents)
{
    private readonly CatalogQueryTranslation translation = new(validateTextProperty, originalParents);
    private readonly List<string> filters = [];
    private readonly List<string> sortKeys = [];
    private int activeSortKeys;

    public long Offset { get; private set; }
    public int? Limit { get; private set; }
    public string? Projection { get; private set; }

    public void RestrictToFirst() => Limit = Math.Min(Limit ?? 1, 1);

    public static CatalogQueryPlan Parse(Expression expression, CatalogQueryProvider provider)
    {
        var plan = new CatalogQueryPlan(provider.ValidateTextProperty, provider.DefaultOrder, provider.OriginalParents);
        plan.Read(expression, provider);
        return plan;
    }

    internal void RequireUpdateShape()
    {
        RequireUnpagedRecords();
        if (sortKeys.Count != 0)
        {
            throw new UnsupportedCatalogQueryException("ordering an update query");
        }
    }

    public void AddFilter(LambdaExpression predicate)
    {
        RequireUnpagedRecords();
        if (predicate is not Expression<Func<CatalogItem, bool>> filter)
        {
            throw new UnsupportedCatalogQueryException("this filter signature");
        }

        filters.Add(translation.TranslateFilter(filter));
    }

    public IQuery CreateQuery(Collection collection, string selection, bool ordered)
    {
        var scope = QuoteIdentifier(collection.Scope.Name);
        var name = QuoteIdentifier(collection.Name);
        var where = filters.Count == 0 ? "" : $" WHERE {string.Join(" AND ", filters)}";
        var order = ordered ? $" ORDER BY {string.Join(", ", sortKeys.Append(defaultOrder))}" : "";
        var parameters = translation.Parameters;
        var paging = "";
        if (ordered && Limit is { } count)
        {
            parameters.SetInt("pageSize", count);
            paging = " LIMIT $pageSize";
        }

        if (ordered && Offset > 0)
        {
            parameters.SetLong("pageStart", Offset);
            paging += " OFFSET $pageStart";
        }

        var query = collection.Database.CreateQuery($"SELECT {selection} FROM {scope}.{name} AS doc{where}{order}{paging}");
        query.Parameters = parameters;
        return query;
    }

    private void Read(Expression expression, CatalogQueryProvider provider)
    {
        if (expression is ConstantExpression { Value: CatalogDocumentQuery<CatalogItem> root }
            && ReferenceEquals(root.Provider, provider) && ReferenceEquals(root.Expression, expression))
        {
            return;
        }

        if (expression is not MethodCallExpression call || call.Method.DeclaringType != typeof(Queryable)
            || call.Arguments.Count != 2)
        {
            throw new UnsupportedCatalogQueryException("this LINQ expression");
        }

        Read(call.Arguments[0], provider);
        var argument = call.Arguments[1];
        switch (call.Method.Name)
        {
            case nameof(Queryable.Where):
                AddFilter(ReadLambda(argument));
                break;
            case nameof(Queryable.OrderBy):
            case nameof(Queryable.OrderByDescending):
                AddSort(ReadLambda(argument), call.Method.Name == nameof(Queryable.OrderByDescending), secondary: false);
                break;
            case nameof(Queryable.ThenBy):
            case nameof(Queryable.ThenByDescending):
                AddSort(ReadLambda(argument), call.Method.Name == nameof(Queryable.ThenByDescending), secondary: true);
                break;
            case nameof(Queryable.Skip) when argument is ConstantExpression { Value: int skip }:
                Skip(skip);
                break;
            case nameof(Queryable.Take) when argument is ConstantExpression { Value: int take }:
                Limit = Math.Min(Limit ?? int.MaxValue, Math.Max(0, take));
                break;
            case nameof(Queryable.Select):
                Select(ReadLambda(argument));
                break;
            default:
                throw new UnsupportedCatalogQueryException($"the LINQ operator '{call.Method.Name}'");
        }
    }

    internal static LambdaExpression ReadLambda(Expression expression) =>
        expression is UnaryExpression { NodeType: ExpressionType.Quote, Operand: LambdaExpression lambda }
            ? lambda
            : throw new UnsupportedCatalogQueryException("this LINQ argument");

    private void AddSort(LambdaExpression selector, bool descending, bool secondary)
    {
        RequireUnpagedRecords();
        if (secondary && sortKeys.Count == 0)
        {
            throw new UnsupportedCatalogQueryException("ThenBy without a primary sort key");
        }

        var key = translation.TranslateSort(selector);
        if (!secondary)
        {
            // LINQ's primary ordering is stable, so earlier sort keys still break ties.
            activeSortKeys = 0;
        }

        sortKeys.Insert(activeSortKeys++, key + (descending ? " DESC" : " ASC"));
    }

    private void Select(LambdaExpression selector)
    {
        if (Projection is not null || selector.Parameters.Count != 1
            || selector.Parameters[0].Type != typeof(CatalogItem))
        {
            throw new UnsupportedCatalogQueryException("this projection");
        }

        if (selector.Body != selector.Parameters[0])
        {
            Projection = translation.TranslateSort(selector);
        }
    }

    private void Skip(int count)
    {
        count = Math.Max(0, count);
        Offset += Limit is { } remaining ? Math.Min(remaining, count) : count;
        if (Limit is { } previous)
        {
            Limit = Math.Max(0, previous - count);
        }
    }

    private void RequireUnpagedRecords()
    {
        if (Offset > 0 || Limit.HasValue || Projection is not null)
        {
            throw new UnsupportedCatalogQueryException("filtering or sorting after paging or projection");
        }
    }

    private static string QuoteIdentifier(string value) => "`" + value.Replace("`", "``", StringComparison.Ordinal) + "`";
}
