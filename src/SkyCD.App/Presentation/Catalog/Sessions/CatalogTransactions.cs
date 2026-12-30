using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Threading;
using SkyCD.Database.CouchbaseLite;
using SkyCD.SDK.Database.Catalog.Properties;
using CblDatabase = Couchbase.Lite.Database;

namespace SkyCD.Presentation.Catalog;

internal sealed class CatalogTransactions
{
    private static readonly AsyncLocal<Scope?> Current = new();

    internal bool IsActive
    {
        get
        {
            if (Current.Value is not { } scope) return false;
            if (!ReferenceEquals(scope.Owner, this) || !scope.IsActive)
                throw new InvalidOperationException("This catalog handle cannot participate in the active transaction.");
            return true;
        }
    }

    internal void VerifyAccess() => _ = IsActive;

    internal static bool IsActiveFor(CblDatabase database) =>
        Current.Value is { IsActive: true } scope && ReferenceEquals(scope.Database, database);

    // The native batch runs on a dedicated thread. Preserve the command's ambient catalog
    // and audit actor when dispatching a command there after the callback has awaited.
    internal static void Run(CblDatabase database, Action command) =>
        DatabaseGate.Run(database, PreserveContext(database, command));

    internal static void InBatch(CblDatabase database, Action command) =>
        DatabaseGate.InBatch(database, PreserveContext(database, command));

    private static Action PreserveContext(CblDatabase database, Action command) =>
        IsActiveFor(database) && ExecutionContext.Capture() is { } context
            ? () => ExecutionContext.Run(context, _ => command(), null)
            : command;

    internal static void RestorePropertiesOnRollback(CblDatabase database, PropertiesCollection? properties,
        Action<PropertiesCollection?> restore)
    {
        var entries = properties is null ? null : new List<KeyValuePair<string, object?>>(properties);
        OnRollback(database, () =>
        {
            if (properties is not null && entries is not null)
            {
                properties.Clear();
                foreach (var (key, value) in entries) properties[key] = value;
            }
            restore(properties);
        });
    }

    internal static void AfterCommit(CblDatabase database, Action notify)
    {
        if (IsActiveFor(database))
            Current.Value!.Notifications.Add(() => PublishOnUiAsync(notify));
        else
            notify();
    }

    internal static void OnRollback(CblDatabase database, Action restore)
    {
        if (IsActiveFor(database)) Current.Value!.Restorations.Push(restore);
    }

    internal static bool DeferUntilCommit(CblDatabase database, Func<Task> notify)
    {
        if (!IsActiveFor(database)) return false;
        Current.Value!.Notifications.Add(notify);
        return true;
    }

    internal async Task<TResult> RunAsync<TResult>(CblDatabase database,
        Func<CancellationToken, Task<TResult>> operation, Func<Task>? onRollback,
        CancellationToken cancellationToken, SemaphoreSlim? mutation = null)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (Current.Value is not null)
            throw new InvalidOperationException("Nested catalog transactions are not supported.");

        var scope = new Scope(this, database);
        bool started = false;
        TResult result;
        try
        {
            // Independent catalog mutations acquire this semaphore before entering the database gate.
            if (mutation is not null) await mutation.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                result = await DatabaseGate.InTransactionAsync(database, async token =>
                {
                    started = true;
                    Current.Value = scope;
                    try
                    {
                        return await operation(token).ConfigureAwait(false);
                    }
                    finally
                    {
                        scope.IsActive = false;
                        Current.Value = null;
                    }
                }, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                while (scope.Restorations.TryPop(out var restore)) restore();
                throw;
            }
            finally
            {
                mutation?.Release();
            }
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

        foreach (var notify in scope.Notifications)
            await notify().ConfigureAwait(false);
        return result;
    }

    private static async Task PublishOnUiAsync(Action notify)
    {
        if (Application.Current is null || Dispatcher.UIThread.CheckAccess())
            notify();
        else
            await Dispatcher.UIThread.InvokeAsync(notify);
    }

    private sealed class Scope(CatalogTransactions owner, CblDatabase database)
    {
        internal CatalogTransactions Owner { get; } = owner;
        internal CblDatabase Database { get; } = database;
        internal bool IsActive { get; set; } = true;
        internal List<Func<Task>> Notifications { get; } = [];
        internal Stack<Action> Restorations { get; } = [];
    }
}
