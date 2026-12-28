using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using Couchbase.Lite;
using IQuery = Couchbase.Lite.Query.IQuery;
using IResultSet = Couchbase.Lite.Query.IResultSet;
using SkyCD.Core.Storage.Exceptions;
using SkyCD.Database.CouchbaseLite.Queries;
using IQueryable = System.Linq.IQueryable;

namespace SkyCD.Core.Storage;

internal interface IPluginTableQueryBackend
{
    Type RecordType { get; }
    TResult ReadQuery<TResult>(Func<Collection, IQuery> createQuery, Func<IResultSet, TResult> project);
    object ReadRecord(DictionaryObject dictionary);
}

internal sealed class PluginTableQueryProvider(IPluginTableQueryBackend backend)
    : IQueryProvider
{
    internal Type RecordType => backend.RecordType;

    private LinqQueryPlan Parse(Expression expression) =>
        LinqQueryPlan.Parse(expression, RecordType,
            root => root.Value is IPluginTableQueryRoot query
                && ReferenceEquals(query.Provider, this) && ReferenceEquals(query.Expression, root),
            PluginTableQueryOptions.Instance);

    public IQueryable CreateQuery(Expression expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        var elementType = expression.Type.GetGenericArguments().Single();
        var queryType = typeof(PluginTableDocumentQuery<>).MakeGenericType(elementType);
        return (IQueryable)Activator.CreateInstance(queryType, this, expression)!;
    }

    public IQueryable<T> CreateQuery<T>(Expression expression) =>
        new PluginTableDocumentQuery<T>(this, expression);

    public object Execute(Expression expression)
    {
        if (expression is not MethodCallExpression call || call.Method.DeclaringType != typeof(Queryable)
            || call.Arguments.Count is < 1 or > 2)
        {
            throw new UnsupportedPluginQueryException("this LINQ execution expression");
        }

        if (call.Method.Name is not (nameof(Queryable.Count) or nameof(Queryable.LongCount) or nameof(Queryable.Any)))
        {
            throw new UnsupportedPluginQueryException($"the LINQ operator '{call.Method.Name}'");
        }

        var plan = Parse(call.Arguments[0]);
        if (call.Arguments.Count == 2)
        {
            plan.AddFilter(plan.ReadLambda(call.Arguments[1]));
        }

        if (call.Method.Name == nameof(Queryable.Any))
        {
            plan.RestrictToFirst();
            return backend.ReadQuery(
                collection => plan.CreateQuery(collection, $"1 AS {PluginTableRepositoryResult.Name}", ordered: true),
                results => results.Any());
        }

        var count = backend.ReadQuery(
            collection => plan.CreateQuery(collection,
                $"COUNT(*) AS {PluginTableRepositoryResult.Name}", ordered: false),
            results => results.Single().GetLong(PluginTableRepositoryResult.Name));
        count = Math.Min(Math.Max(0, count - plan.Offset), plan.Limit ?? long.MaxValue);
        return call.Method.Name == nameof(Queryable.Count) ? (object)checked((int)count) : count;
    }

    public TResult Execute<TResult>(Expression expression) => (TResult)Execute(expression);

    internal IEnumerable<T> Read<T>(Expression expression, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var plan = Parse(expression);
        if (plan.Projection is null && typeof(T) == RecordType)
        {
            var records = backend.ReadQuery(
                collection => plan.CreateQuery(collection,
                    $"doc AS {PluginTableRepositoryResult.Name}", ordered: true),
                results => ReadRecords<T>(results, cancellationToken));
            return records;
        }

        if (plan.Projection is not { } projection || plan.ProjectionType != typeof(T)
            || !IsSupportedProjection(typeof(T)))
        {
            throw new UnsupportedPluginQueryException("this result type");
        }

        return backend.ReadQuery(
            collection => plan.CreateQuery(collection,
                $"{projection} AS {PluginTableRepositoryResult.Name}", ordered: true),
            results => ReadValues<T>(results, cancellationToken));
    }

    private IEnumerable<T> ReadRecords<T>(IResultSet results, CancellationToken cancellationToken)
    {
        var records = new List<T>();
        foreach (var row in results)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dictionary = row.GetDictionary(PluginTableRepositoryResult.Name);
            if (dictionary is null)
            {
                continue;
            }

            records.Add((T)backend.ReadRecord(dictionary));
        }

        return records;
    }

    private static List<T> ReadValues<T>(IResultSet results, CancellationToken cancellationToken)
    {
        var values = new List<T>();
        foreach (var row in results)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var raw = row.GetValue(PluginTableRepositoryResult.Name);
            if (raw is null)
            {
                values.Add(default!);
                continue;
            }

            values.Add((T)ConvertScalar(raw, typeof(T)));
        }

        return values;
    }

    private static object ConvertScalar(object value, Type targetType)
    {
        var nullable = Nullable.GetUnderlyingType(targetType);
        if (nullable is not null)
        {
            return ConvertScalar(value, nullable);
        }

        if (targetType.IsEnum)
        {
            return Enum.Parse(targetType, Convert.ToString(value, CultureInfo.InvariantCulture)!, ignoreCase: true);
        }

        if (targetType == typeof(string))
        {
            return Convert.ToString(value, CultureInfo.InvariantCulture)!;
        }

        if (targetType == typeof(bool))
        {
            return Convert.ToBoolean(value, CultureInfo.InvariantCulture);
        }

        if (targetType == typeof(Guid))
        {
            return Guid.Parse(Convert.ToString(value, CultureInfo.InvariantCulture)!);
        }

        if (targetType == typeof(DateTime))
        {
            return DateTime.Parse(Convert.ToString(value, CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind);
        }

        if (targetType == typeof(DateTimeOffset))
        {
            return DateTimeOffset.Parse(Convert.ToString(value, CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind);
        }

        return Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture);
    }

    private static bool IsSupportedProjection(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsEnum || type == typeof(string) || type == typeof(bool)
            || type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte)
            || type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort) || type == typeof(sbyte)
            || type == typeof(double) || type == typeof(float) || type == typeof(decimal)
            || type == typeof(Guid) || type == typeof(DateTime) || type == typeof(DateTimeOffset);
    }
}
