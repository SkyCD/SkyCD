using Microsoft.Playwright;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Capabilities.Accounts;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed class MagixAccountSession : IAccountSession
{
    private static readonly SemaphoreSlim Gate = new(1);
    private const string Provider = "magix";

    public async Task<AccountConnectionResult> ConnectAsync(CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            var (names, state, fingerprint) = await MagixServiceCenter.ReadAsync(null, true, cancellationToken);
            if (names is null || fingerprint is null)
            {
                return new AccountConnectionResult { Success = false, Error = "MAGIX sign-in is required." };
            }

            var previous = await MagixSnapshotStore.ReadAsync(cancellationToken);
            var id = previous?.AccountFingerprint == fingerprint ? previous.AccountId : Guid.NewGuid().ToString("N");
            await MagixSnapshotStore.SaveAsync(new MagixSnapshot(id, fingerprint, state, DateTimeOffset.UtcNow, names),
                cancellationToken);
            return new AccountConnectionResult { Success = true, AccountId = id };
        }
        catch (PlaywrightException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new AccountConnectionResult
            {
                Success = false,
                Error = OperatingSystem.IsWindows()
                    ? "Could not complete MAGIX sign-in in Microsoft Edge."
                    : "Could not complete MAGIX sign-in in Google Chrome."
            };
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task<AccountSessionStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        MagixSnapshot? snapshot;
        try
        {
            snapshot = await MagixSnapshotStore.ReadAsync(cancellationToken);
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
            if (await MagixSnapshotStore.ReadAsync(cancellationToken) is not { BrowserState: { } state } snapshot)
            {
                return;
            }

            var (names, renewedState, _) = await MagixServiceCenter.ReadAsync(state, false, cancellationToken);
            var next = names is null
                ? snapshot with { BrowserState = null }
                : snapshot with { BrowserState = renewedState, SyncedAt = DateTimeOffset.UtcNow, ProductNames = names };
            await MagixSnapshotStore.SaveAsync(next, cancellationToken);
        }
        catch (PlaywrightException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new MagixServiceCenterException();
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
            MagixSnapshotStore.Delete();
        }
        finally
        {
            Gate.Release();
        }
    }
}
