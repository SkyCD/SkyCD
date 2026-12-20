using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Extensions;
using SkyCD.SDK.Models;

namespace SkyCD.Plugin.Runtime.Managers;

/// <summary>Preserves the underlying query plan while applying the writer's projection to complete items.</summary>
internal sealed class ProjectedCatalogQuery<T>(IQueryable<T> query, Func<CatalogItem, CatalogItem> project)
    : IOrderedQueryable<T>, IAsyncEnumerable<T>
{
    public Type ElementType => typeof(T);
    public Expression Expression => query.Expression;
    public IQueryProvider Provider => new ProjectedProvider(query.Provider, project);

    public IEnumerator<T> GetEnumerator() => query.AsEnumerable().Select(Project).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public async IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        if (query is IAsyncEnumerable<T> asynchronous)
        {
            await foreach (var value in asynchronous.WithCancellation(cancellationToken))
            {
                yield return Project(value);
            }
        }
        else
        {
            foreach (var value in query)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return Project(value);
            }
        }
    }

    private T Project(T value) => value is CatalogItem record ? (T)(object)project(record) : value;

    private sealed class ProjectedProvider(IQueryProvider source, Func<CatalogItem, CatalogItem> project) : IQueryProvider
    {
        public IQueryable CreateQuery(Expression expression)
        {
            var inner = source.CreateQuery(expression);
            var wrapper = typeof(ProjectedCatalogQuery<>).MakeGenericType(inner.ElementType);
            return (IQueryable)Activator.CreateInstance(wrapper, inner, project)!;
        }

        public IQueryable<TElement> CreateQuery<TElement>(Expression expression) =>
            new ProjectedCatalogQuery<TElement>(source.CreateQuery<TElement>(expression), project);

        public object? Execute(Expression expression)
        {
            RejectUpdate(expression);
            var result = source.Execute(expression);
            return result is CatalogItem record ? project(record) : result;
        }

        public TResult Execute<TResult>(Expression expression)
        {
            RejectUpdate(expression);
            var result = source.Execute<TResult>(expression);
            return result is CatalogItem record ? (TResult)(object)project(record) : result;
        }

        private static void RejectUpdate(Expression expression)
        {
            if (expression is MethodCallExpression call && call.Method.DeclaringType == typeof(CatalogQueryExtensions) &&
                call.Method.Name == nameof(CatalogQueryExtensions.ExecuteUpdateAsync))
            {
                throw new NotSupportedException("A file writer cannot update its catalog repository.");
            }
        }
    }
}
