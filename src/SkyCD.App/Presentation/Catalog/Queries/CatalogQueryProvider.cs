using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Core.Catalog.FileFormats;
using SkyCD.Core.Catalog.Persistence;
using SkyCD.SDK.Database.Catalog.Queries;
using IResultSet = Couchbase.Lite.Query.IResultSet;
using SkyCD.Documents.Repository;
using SkyCD.Presentation.Exceptions;

using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.Presentation.Catalog;

internal sealed class CatalogQueryProvider(CatalogSnapshotReader reader,
    Func<CatalogQueryPlan, IReadOnlyDictionary<string, object?>, CancellationToken, Task<int>>? update = null, bool preserveInsertionOrder = false, bool originalParents = false)
    : IQueryProvider
{
    private const string Result = "queryResult";

    internal bool OriginalParents => originalParents;

    internal string DefaultOrder => preserveInsertionOrder ? "META(doc).sequence ASC" : "META(doc).id ASC";

    internal string ValidateTextProperty(string name) => reader.ValidateTextProperty(name);

    private Task<int> ExecuteUpdateAsync(Expression query,
        IReadOnlyList<(Expression<Func<CatalogItem, object?>> Property, object? Value)> assignments,
        CancellationToken cancellationToken)
    {
        if (update is null)
        {
            throw new NotSupportedException("This catalog query does not support updates.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var plan = CatalogQueryPlan.Parse(query, this);
        plan.RequireUpdateShape();
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (property, value) in assignments)
        {
            var name = CatalogQueryTranslation.ReadTextProperty(property.Body, property.Parameters[0])
                ?? throw new UnsupportedCatalogQueryException("an update selector outside Properties");
            var key = ValidateTextProperty(name);
            var json = value is JsonElement element ? element : JsonSerializer.SerializeToElement(value, JsonSerializerOptions.Web);
            if (!NativeJsonPropertyValue.TryRead(json, out var stored))
            {
                throw new UnsupportedCatalogQueryException("a property value that cannot be stored as JSON");
            }
            if (!values.TryAdd(key, stored))
            {
                throw new UnsupportedCatalogQueryException("multiple assignments to the same property");
            }
        }

        if (values.Count == 0)
        {
            throw new UnsupportedCatalogQueryException("an update without assignments");
        }

        return update(plan, values, cancellationToken);
    }

    public IQueryable CreateQuery(Expression expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        var elementType = expression.Type.GetGenericArguments().Single();
        var queryType = typeof(CatalogDocumentQuery<>).MakeGenericType(elementType);
        return (IQueryable)Activator.CreateInstance(queryType, this, expression)!;
    }

    public IQueryable<T> CreateQuery<T>(Expression expression) =>
        new CatalogDocumentQuery<T>(this, expression);

    public object Execute(Expression expression)
    {
        if (expression is MethodCallExpression updateCall &&
            updateCall.Method.DeclaringType == typeof(CatalogQueryExtensions) &&
            updateCall.Method.Name == nameof(CatalogQueryExtensions.ExecuteUpdateAsync) &&
            updateCall.Arguments.Count == 3 &&
            updateCall.Arguments[1] is ConstantExpression
            {
                Value: (Expression<Func<CatalogItem, object?>> Property, object? Value)[] assignments
            } &&
            updateCall.Arguments[2] is ConstantExpression { Value: CancellationToken cancellationToken })
        {
            return ExecuteUpdateAsync(updateCall.Arguments[0], assignments, cancellationToken);
        }

        if (expression is not MethodCallExpression call || call.Method.DeclaringType != typeof(Queryable)
            || call.Arguments.Count is < 1 or > 2)
        {
            throw new UnsupportedCatalogQueryException("this LINQ execution expression");
        }

        if (call.Method.Name is not (nameof(Queryable.Count) or nameof(Queryable.LongCount) or nameof(Queryable.Any)))
        {
            throw new UnsupportedCatalogQueryException($"the LINQ operator '{call.Method.Name}'");
        }

        var plan = CatalogQueryPlan.Parse(call.Arguments[0], this);
        if (call.Arguments.Count == 2)
        {
            plan.AddFilter(CatalogQueryPlan.ReadLambda(call.Arguments[1]));
        }

        if (call.Method.Name == nameof(Queryable.Any))
        {
            // The database can stop after the first match in the requested range.
            plan.RestrictToFirst();
            return reader.ReadQuery(collection => plan.CreateQuery(collection, $"1 AS {Result}", ordered: true),
                (_, _, results) => results.Any(), false, CancellationToken.None);
        }

        var count = reader.ReadQuery(
            collection => plan.CreateQuery(collection, $"COUNT(*) AS {Result}", ordered: false),
            (_, _, results) => results.Single().GetLong(Result), 0L, CancellationToken.None);
        count = Math.Min(Math.Max(0, count - plan.Offset), plan.Limit ?? long.MaxValue);
        return call.Method.Name == nameof(Queryable.Count) ? (object)checked((int)count) : count;
    }

    public TResult Execute<TResult>(Expression expression) => (TResult)Execute(expression);

    public IEnumerable<T> Read<T>(Expression expression, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var plan = CatalogQueryPlan.Parse(expression, this);
        if (plan.Projection is null && typeof(T) == typeof(CatalogItem))
        {
            var records = reader.ReadQueryRecords(
                collection => plan.CreateQuery(collection, $"doc AS {CatalogDocumentRepository.QueryResultName}", ordered: true),
                cancellationToken);
            return (IEnumerable<T>)records;
        }

        if (plan.Projection is not { } projection || (typeof(T) != typeof(string) && typeof(T) != typeof(long) && typeof(T) != typeof(int) && !typeof(T).IsEnum))
        {
            throw new UnsupportedCatalogQueryException("this result type");
        }

        return reader.ReadQuery<List<T>>(
            collection => plan.CreateQuery(collection, $"{projection} AS {Result}", ordered: true),
            (_, _, results) => ReadValues<T>(results, cancellationToken), [], cancellationToken);
    }

    private static List<T> ReadValues<T>(IResultSet results, CancellationToken cancellationToken)
    {
        var values = new List<T>();
        foreach (var row in results)
        {
            cancellationToken.ThrowIfCancellationRequested();
            object? value = typeof(T) == typeof(long) ? row.GetLong(Result) :
                typeof(T) == typeof(int) ? row.GetInt(Result) :
                typeof(T).IsEnum ? Enum.ToObject(typeof(T), row.GetInt(Result)) : row.GetString(Result);
            values.Add((T)value!);
        }

        return values;
    }
}
