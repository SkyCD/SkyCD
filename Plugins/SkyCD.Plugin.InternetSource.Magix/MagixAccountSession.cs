using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Capabilities.Accounts;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed class MagixAccountSession : IAccountSession
{
    private static readonly SemaphoreSlim Gate = new(1);
    private static readonly Lazy<MagixSnapshotStore> Snapshot = new(static () => new MagixSnapshotStore());
    private const string Provider = "magix";

    public async Task<AccountConnectionResult> ConnectAsync(CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            (string[] Names, string State, string Fingerprint)? connection;
            try
            {
                connection = await MagixServiceCenter.ConnectAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return SignInFailure(exception is MagixBrowserPluginException or MagixServiceCenterException
                    ? exception.Message
                    : $"SkyCD could not complete the MAGIX browser handoff ({exception.GetType().Name}).");
            }

            if (connection is not { } signedIn)
            {
                return SignInFailure("MAGIX sign-in is required.");
            }

            try
            {
                var previous = await Snapshot.Value.ReadAsync(cancellationToken);
                var id = previous?.AccountFingerprint == signedIn.Fingerprint ? previous.AccountId : Guid.NewGuid().ToString("N");
                Snapshot.Value.Save(new MagixSnapshot(id, signedIn.Fingerprint, signedIn.State,
                    DateTimeOffset.UtcNow, signedIn.Names), cancellationToken);
                return new AccountConnectionResult { Success = true, AccountId = id };
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return SignInFailure($"SkyCD could not save the encrypted MAGIX session ({exception.GetType().Name}).");
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    private static AccountConnectionResult SignInFailure(string message) => new()
    {
        Success = false,
        Error = message
    };

    public async Task<AccountSessionStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        MagixSnapshot? snapshot;
        try
        {
            snapshot = await Snapshot.Value.ReadAsync(cancellationToken);
        }
        finally
        {
            Gate.Release();
        }

        return new AccountSessionStatus
        {
            ProviderId = Provider,
            DisplayName = "MAGIX",
            AccountId = snapshot?.AccountId ?? string.Empty,
            AccountEmail = snapshot is null ? null : "MAGIX Service Center",
            IsConnected = snapshot?.BrowserState is not null,
            LastSyncedUtc = snapshot?.SyncedAt,
            Products = snapshot?.ProductNames.Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(name => new AccountOwnedProduct
                {
                    Id = AccountNormalization.BuildId(Provider, "license", name),
                    Product = name,
                    Status = "active"
                }).ToArray() ?? []
        };
    }

    public async Task SyncAsync(CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            if (await Snapshot.Value.ReadAsync(cancellationToken) is not { BrowserState: { } state } snapshot)
            {
                return;
            }

            var (names, renewedState) = await MagixHttpRefresh.ReadAsync(state, cancellationToken);
            var next = names is null
                ? snapshot with { BrowserState = null }
                : snapshot with { BrowserState = renewedState, SyncedAt = DateTimeOffset.UtcNow, ProductNames = names };
            Snapshot.Value.Save(next, cancellationToken);
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            Snapshot.Value.Delete();
        }
        finally
        {
            Gate.Release();
        }
    }
}
