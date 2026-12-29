using SkyCD.Database.CouchbaseLite;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CblDatabase = Couchbase.Lite.Database;

namespace SkyCD.Core.Storage;

internal sealed class PluginStorageTransactions(CblDatabase database, string pluginId)
{
    private static readonly AsyncLocal<ActiveTransaction?> Current = new();

    internal void EnsureAccess()
    {
        if (Current.Value is { } transaction && ReferenceEquals(database, transaction.Database) &&
            (!transaction.IsActive || !string.Equals(pluginId, transaction.PluginId, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("This plugin storage handle cannot participate in the active transaction.");
        }
    }

    internal void AfterCommit(Action notify)
    {
        EnsureAccess();
        if (Current.Value is { } transaction && ReferenceEquals(database, transaction.Database))
            transaction.Notifications.Add(notify);
        else
            notify();
    }

    internal async Task<TResult> RunAsync<TResult>(Func<CancellationToken, Task<TResult>> operation,
        Func<Task>? onRollback, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (Current.Value is not null)
            throw new InvalidOperationException("Nested plugin storage transactions are not supported.");

        var transaction = new ActiveTransaction(database, pluginId);
        bool started = false;
        TResult result;
        try
        {
            result = await DatabaseGate.InTransactionAsync(database, async token =>
            {
                started = true;
                Current.Value = transaction;
                try
                {
                    return await operation(token).ConfigureAwait(false);
                }
                finally
                {
                    transaction.IsActive = false;
                    Current.Value = null;
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (started && onRollback is not null)
        {
            try
            {
                await onRollback().ConfigureAwait(false);
            }
            catch (Exception cleanupFailure)
            {
                throw new AggregateException(failure, cleanupFailure);
            }

            throw;
        }

        foreach (var notify in transaction.Notifications)
            notify();
        return result;
    }

    private sealed class ActiveTransaction(CblDatabase database, string pluginId)
    {
        internal CblDatabase Database { get; } = database;
        internal string PluginId { get; } = pluginId;
        internal bool IsActive { get; set; } = true;
        internal List<Action> Notifications { get; } = [];
    }
}
