using System.Security.Cryptography;
using System.Text;
using SkyCD.Core.OAuth;
using SkyCD.Plugin.InternetSource.Magix.Exceptions;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.Plugin.InternetSource.Magix.Sources;
using SkyCD.SDK.Services;
using SkyCD.SDK.Capabilities.Accounts;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed class MagixAccountSession : IAccountSession
{
    private static readonly SemaphoreSlim Gate = new(1);
    private static readonly Lazy<MagixSnapshotStore> Snapshot = new(static () => new MagixSnapshotStore());
    private const string Provider = "magix";

    private readonly IPluginIconResolver iconResolver;

    private readonly INetworkAvailability networkAvailability;

    public MagixAccountSession(IPluginIconResolver iconResolver, INetworkAvailability networkAvailability)
    {
        this.iconResolver = iconResolver ?? throw new ArgumentNullException(nameof(iconResolver));
        this.networkAvailability = networkAvailability ?? throw new ArgumentNullException(nameof(networkAvailability));
    }

    public object Icon => iconResolver.ResolvePluginIcon<MagixAccountSession>();

    public async Task<AccountConnectionResult> ConnectAsync(CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            if (!networkAvailability.IsOnline)
            {
                return SignInFailure("MAGIX sign-in is unavailable while offline.");
            }

            MagixServiceCenter.ConnectedAccount? connection;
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
                    DateTimeOffset.UtcNow, signedIn.Names, signedIn.Products, signedIn.Email), cancellationToken);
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

        return BuildStatus(snapshot);
    }

    private static AccountSessionStatus BuildStatus(MagixSnapshot? snapshot) =>
        new()
        {
            ProviderId = Provider,
            DisplayName = "MAGIX",
            AccountId = snapshot?.AccountId ?? string.Empty,
            AccountEmail = snapshot is null ? null : snapshot.AccountEmail ?? "MAGIX Service Center",
            IsConnected = snapshot?.BrowserState is not null,
            LastSyncedUtc = snapshot?.SyncedAt,
            Products = snapshot?.ProductNames.Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(name => new AccountOwnedProduct
                {
                    Id = RecordId(name),
                    Product = name,
                    Status = "active"
                }).ToArray() ?? []
        };

    public async Task SyncAsync(CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            EnsureRefreshAvailable();
            if (await Snapshot.Value.ReadAsync(cancellationToken) is not { BrowserState: { } state } snapshot)
            {
                return;
            }

            var (names, renewedState, products) = await MagixHttpRefresh.ReadAsync(state, cancellationToken);
            var next = names is null
                ? snapshot with { BrowserState = null }
                : snapshot with
                {
                    BrowserState = renewedState,
                    SyncedAt = DateTimeOffset.UtcNow,
                    ProductNames = names,
                    ProductDetails = products
                };
            Snapshot.Value.Save(next, cancellationToken);
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task<IReadOnlyDictionary<string, MagixCatalogProduct>> GetCatalogProductsAsync(string accountId,
        CancellationToken cancellationToken = default)
    {
        var products = await ReadProductDetailsAsync(accountId, cancellationToken);
        return BuildCatalogProducts(products);
    }

    private static IReadOnlyDictionary<string, MagixCatalogProduct> BuildCatalogProducts(MagixProductDetails[] products) =>
        products.GroupBy(product => RecordId(product.Name), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => new MagixCatalogProduct(
                group.Select(product => product.SerialNumber).FirstOrDefault(serial => serial is not null),
                group.SelectMany(product => product.Downloads).DistinctBy(download => download.Url).ToArray()),
                StringComparer.Ordinal);

    public async Task<string?> ExportFolderConnectionAsync(string accountId, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            var snapshot = await Snapshot.Value.ReadAsync(cancellationToken);
            return snapshot?.AccountId == accountId && snapshot.BrowserState is { } state
                ? ProtectFolderState(accountId, state)
                : null;
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task<MagixFolderRefresh?> RefreshFolderAsync(string accountId, string encryptedConnection,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureRefreshAvailable();
        var plaintext = OAuthDataProtectorFactory.Create().Unprotect(Convert.FromBase64String(encryptedConnection),
            FolderPurpose(accountId));
        string state;
        try
        {
            state = Encoding.UTF8.GetString(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }

        var (names, renewedState, products) = await MagixHttpRefresh.ReadAsync(state, cancellationToken);
        if (names is null || renewedState is null || products is null)
        {
            return null;
        }

        var snapshot = new MagixSnapshot(accountId, string.Empty, renewedState, DateTimeOffset.UtcNow, names);
        return new MagixFolderRefresh(BuildStatus(snapshot), ProtectFolderState(accountId, renewedState),
            BuildCatalogProducts(products));
    }

    private void EnsureRefreshAvailable()
    {
        if (!networkAvailability.IsOnline)
        {
            throw new MagixOfflineException();
        }
    }

    private static string ProtectFolderState(string accountId, string state)
    {
        var plaintext = Encoding.UTF8.GetBytes(state);
        try
        {
            return Convert.ToBase64String(OAuthDataProtectorFactory.Create().Protect(plaintext, FolderPurpose(accountId)));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static byte[] FolderPurpose(string accountId) => Encoding.UTF8.GetBytes($"SkyCD.Magix.Folder:{accountId}");

    private static string RecordId(string product) => AccountNormalization.BuildId(Provider, "license", product);

    private static async Task<MagixProductDetails[]> ReadProductDetailsAsync(string accountId,
        CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            var snapshot = await Snapshot.Value.ReadAsync(cancellationToken);
            return snapshot?.AccountId == accountId ? snapshot.ProductDetails ?? [] : [];
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task EndImportSessionAsync(string accountId)
    {
        await Gate.WaitAsync();
        try
        {
            if (await Snapshot.Value.ReadAsync(CancellationToken.None) is { BrowserState: not null } snapshot &&
                string.Equals(snapshot.AccountId, accountId, StringComparison.Ordinal))
            {
                Snapshot.Value.Save(snapshot with { BrowserState = null }, CancellationToken.None);
            }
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
