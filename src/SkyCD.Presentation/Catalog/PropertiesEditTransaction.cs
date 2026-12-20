using System;
using System.Threading.Tasks;
using SkyCD.Core.UndoRedo;
using SkyCD.Presentation.UndoRedo;

namespace SkyCD.Presentation.Catalog;

/// <summary>Groups catalog changes made by all Properties tab instances, including across commit retries.</summary>
/// <remarks>Each individual persisted write uses a synchronous database batch. Never hold a database lock
/// across an await in a plugin callback. Successfully applied changes remain in the group until confirmation
/// succeeds or the dialog is cancelled.</remarks>
internal sealed class PropertiesEditTransaction(CatalogUndoManager? undoManager, string title)
{
    private UndoTransaction? transaction;
    internal bool HasPendingChanges => transaction?.Actions.Count > 0;
    internal bool HasCommittedChanges { get; private set; }
    internal bool HasUntrackedChanges { get; private set; }

    internal async Task<bool> CommitAsync(Func<Task<bool>> commit)
    {
        if (undoManager is null) return await commit();
        transaction ??= new UndoTransaction(title);
        if (!await undoManager.History.RunScopedTransactionAsync(transaction, commit)) return false;

        var completed = transaction;
        transaction = null;
        HasCommittedChanges = completed.Actions.Count > 0;
        if (!HasCommittedChanges) completed.Dispose();
        else HasUntrackedChanges = !undoManager.History.PushAction(completed);
        return true;
    }

    internal void Cancel()
    {
        if (transaction is not { } pending) return;
        transaction = null;
        try { pending.UndoAsync().GetAwaiter().GetResult(); }
        finally { pending.Dispose(); }
    }
}
