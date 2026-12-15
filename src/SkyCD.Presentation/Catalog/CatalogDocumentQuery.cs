using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Presentation.Catalog;

internal sealed class CatalogDocumentQuery<T> : IOrderedQueryable<T>, IAsyncEnumerable<T>
{
    private readonly CatalogQueryProvider provider;

    public CatalogDocumentQuery(CatalogQueryProvider provider, Expression? expression)
    {
        this.provider = provider;
        Expression = expression ?? Expression.Constant(this);
    }

    public Type ElementType => typeof(T);
    public Expression Expression { get; }
    public IQueryProvider Provider => provider;

    public IEnumerator<T> GetEnumerator() =>
        provider.Read<T>(Expression, CancellationToken.None).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public async IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        var records = await Task.Run(() => provider.Read<T>(Expression, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        foreach (var record in records)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return record;
        }
    }
}
