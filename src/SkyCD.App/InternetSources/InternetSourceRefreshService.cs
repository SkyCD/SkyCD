using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using SkyCD.App.Connectivity;
using Microsoft.Extensions.Logging;
using SkyCD.Core.BackgroundServices;
using SkyCD.Core.DependencyInjection;
using SkyCD.Core.OAuth;
using SkyCD.Couchbase;
using SkyCD.Documents;
using SkyCD.Documents.Repository;
using SkyCD.Plugin.Host.Media;
using SkyCD.Plugin.Runtime.Managers;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Plugin.Runtime.Security;
using SkyCD.Presentation.Accounts;
using SkyCD.Presentation.Operations;
using SkyCD.Presentation.Scanning;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Accounts;
using SkyCD.UI.Localization;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.App.InternetSources;

public sealed class InternetSourceRefreshService(
    Func<MainWindowViewModel?> activeCatalog,
    PluginManager pluginManager,
    RepositoryManager repositories,
    ILogger<InternetSourceRefreshService> logger) : IAppBackgroundService
{
    private static readonly HttpClient AssetClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
    });

    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim refreshGate = new(1);
    private Task? schedule;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        schedule = RunScheduleAsync(lifetime.Token);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await lifetime.CancelAsync().ConfigureAwait(false);
        if (schedule is { } running)
        {
            await running.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        await refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        refreshGate.Release();
        lifetime.Dispose();
    }

    private async Task RunScheduleAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!NetworkAvailability.Current.IsOnline)
                {
                    continue;
                }

                try
                {
                    await Dispatcher.UIThread.InvokeAsync<Task>(() => RefreshAsync(),
                        DispatcherPriority.Background, cancellationToken).GetTask().Unwrap().ConfigureAwait(false);
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    logger.LogWarning(exception, "Scheduled Internet source refresh failed.");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    public async Task RefreshAsync(string? requestedId = null)
    {
        Dispatcher.UIThread.VerifyAccess();
        var connectionLost = NetworkAvailability.Current.ConnectionLost;
        if (connectionLost.IsCancellationRequested)
        {
            if (requestedId is not null && activeCatalog() is { } catalog)
            {
                catalog.StatusText = LocalizationService.Current.Get(TextKeys.NetworkOffline);
            }
            return;
        }

        if (schedule is null || lifetime.IsCancellationRequested ||
            activeCatalog() is not { IsCatalogLoading: false, HasLockedCatalogProperties: false } vm || !refreshGate.Wait(0))
        {
            return;
        }

        using var refreshCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, connectionLost);
        var cancellationToken = refreshCancellation.Token;
        var catalogPath = vm.CurrentCatalogPath;
        bool IsSameCatalog() => !cancellationToken.IsCancellationRequested && ReferenceEquals(activeCatalog(), vm) &&
            !vm.IsCatalogLoading && !vm.HasLockedCatalogProperties && vm.CurrentCatalogPath == catalogPath;

        try
        {
            var candidates = requestedId is null
                ? vm.GetAllCatalogEntries().Where(folder => InternetSourceRefreshSettings.IsDue(folder, DateTimeOffset.UtcNow))
                    .Select(folder => folder.Id).ToArray()
                : [requestedId];
            foreach (var id in candidates)
            {
                if (!IsSameCatalog())
                {
                    break;
                }

                if (vm.GetInternetSource(id) is not { } folder ||
                    (requestedId is null && !InternetSourceRefreshSettings.IsDue(folder, DateTimeOffset.UtcNow)))
                {
                    continue;
                }

                logger.LogInformation("Refreshing internet source {SourceId}.", id);
                var attempt = DateTimeOffset.UtcNow;
                IReadOnlyList<CatalogDocument>? result = null;
                string? error;
                try
                {
                    result = InternetSourceRefreshSettings.IsAccount(folder)
                        ? await ReadRefreshedAccountAsync(folder, cancellationToken)
                        : await ReadRefreshedRemoteAsync(folder, cancellationToken);
                    error = result is null ? LocalizationService.Current.Get(UiKeys.InternetSourceSignInRequired) : null;
                    if (result is null)
                    {
                        logger.LogWarning("Internet source {SourceId} requires sign-in before it can refresh.", id);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    logger.LogInformation("Refresh of internet source {SourceId} was canceled.", id);
                    break;
                }
                catch (RemoteAuthenticationException) when (InternetSourceRefreshSettings.IsAccountConnection(folder))
                {
                    error = LocalizationService.Current.Get(UiKeys.InternetSourceSignInRequired);
                }
                catch (Exception exception)
                {
                    logger.LogWarning("Refresh of internet source {SourceId} failed: {Error}.",
                        id, SecretSanitizer.Sanitize(exception.ToString()));
                    error = LocalizationService.Current.Get(UiKeys.InternetSourceRefreshFailed);
                }

                if (IsSameCatalog())
                {
                    vm.CompleteInternetSourceRefresh(folder, attempt, result, error);
                    if (error is null)
                    {
                        logger.LogInformation("Refreshed internet source {SourceId} with {DocumentCount} documents.",
                            id, result?.Count ?? 0);
                    }

                    if (requestedId is not null && error is not null)
                    {
                        vm.StatusText = error;
                    }
                }
                else
                {
                    logger.LogInformation("Refresh results for internet source {SourceId} were discarded because the active catalog changed or the refresh was canceled.", id);
                }
            }
        }
        finally
        {
            refreshGate.Release();
        }
    }

    private async Task<IReadOnlyList<CatalogDocument>?> ReadRefreshedAccountAsync(
        CatalogDocument folder, CancellationToken cancellationToken)
    {
        var account = CatalogAccountReader.ReadAccountFolders([folder]).Single();
        if (account.ProviderId == "magix")
        {
            if (InternetSourceRefreshSettings.ReadEncryptedConnection(folder.Properties) is not string { Length: > 0 } encrypted ||
                MagixCatalogMigration.ReadConnection(account.AccountKey, encrypted) is not { } state)
            {
                return null;
            }

            var address = AccountAddress(account.ProviderId);
            var credentials = new RemoteCredentials(account.AccountKey, state, anonymous: false);
            var documents = await ScanRemoteSourceAsync(folder, folder.Id, address, credentials, cancellationToken);
            MagixCatalogMigration.MatchLegacyEntries(folder, documents);
            return documents;
        }

        foreach (var session in pluginManager.GetCapabilities<IAccountSession>())
        {
            AccountSessionStatus status;
            try
            {
                status = await CatalogPropertyProtection.RunForAccountAsync(session,
                    () => session.GetStatusAsync(cancellationToken));
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogDebug("Could not read the status of account provider {Provider}: {Error}.",
                    session.GetType().FullName, SecretSanitizer.Sanitize(exception.ToString()));
                continue;
            }
            if (!MatchesAccount(status))
            {
                continue;
            }

            status = await CatalogPropertyProtection.RunForAccountAsync(session, async () =>
            {
                await session.SyncAsync(cancellationToken);
                return await session.GetStatusAsync(cancellationToken);
            });
            if (!MatchesAccount(status))
            {
                return null;
            }

            return AccountCatalogBuilder.BuildDocuments(AccountCatalogBuilder.BuildPlan(status), folder.ParentId);
        }

        return null;

        bool MatchesAccount(AccountSessionStatus status) => status.IsConnected &&
            string.Equals(status.ProviderId, account.ProviderId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(status.AccountId, account.AccountKey, StringComparison.OrdinalIgnoreCase);
    }

    internal static async Task CopyInternetSourceFileAsync(
        InternetSourceFile file, Stream destination, CancellationToken cancellationToken)
    {
        if (file.Owner is not { } owner || file.Path is not { } sourcePath)
        {
            var uri = InternetSourceFile.GetMagixDownloadUri(file.Address)
                ?? throw new RemoteSchemeNotSupportedException("https");
            using var response = await AssetClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await response.Content.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
            return;
        }

        var providers = RemoteCatalogProviderRegistry.Default;
        var location = RemoteLocationParser.Parse(file.Address, providers);
        var credentials = await ReadInternetSourceCredentialsAsync(file.Source, owner, file.Address,
            InternetSourceRefreshSettings.IsAnonymous(file.Source), cancellationToken).ConfigureAwait(false)
            ?? throw new RemoteAuthenticationException(location.Scheme);
        var path = sourcePath.StartsWith('/')
            ? sourcePath
            : location.Path.TrimEnd('/') + "/" + sourcePath;
        var connector = providers.Get(location.Scheme);
        await Task.Run(async () =>
        {
            using var session = connector.Connect(location, credentials, cancellationToken);
            if (session is not IRemoteCatalogFileSession fileSession)
            {
                throw new RemotePlatformNotSupportedException(location.Scheme);
            }

            await fileSession.CopyFileToAsync(path, destination, cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<CatalogDocument>?> ReadRefreshedRemoteAsync(
        CatalogDocument folder, CancellationToken cancellationToken)
    {
        if (!folder.Properties.TryGetValue(InternetSourceRefreshSettings.OwnerKey, out var ownerValue) ||
            ownerValue is not string owner || InternetSourceRefreshSettings.ReadAddress(folder) is not { } address)
        {
            return null;
        }

        var anonymous = InternetSourceRefreshSettings.IsAnonymous(folder);
        var credentials = await ReadInternetSourceCredentialsAsync(folder, owner, address, anonymous, cancellationToken);
        if (credentials is null)
        {
            return null;
        }

        return await ScanRemoteSourceAsync(folder, owner, address, credentials, cancellationToken);
    }

    internal static string AccountAddress(string scheme) => new UriBuilder(scheme, "account").Uri.AbsoluteUri;

    private async Task<IReadOnlyList<CatalogDocument>> ScanRemoteSourceAsync(CatalogDocument folder, string owner,
        string address, RemoteCredentials credentials, CancellationToken cancellationToken)
    {
        var options = new RemoteScanOptions(address, credentials.Username, credentials.Password, credentials.Anonymous,
            folder.Name, folder.ParentId, folder.Properties.ContainsKey("URL"), NetworkTraversal(),
            credentials.AuthMethod, credentials.KeyFilePath, credentials.KeyFilePassphrase, credentials.Domain)
        {
            PreserveFileTransferPaths = true,
        };
        var scanner = new RemoteCatalogScanner(ServiceProvider.Resolve<IMediaTargetMetadataProvider>());
        var result = await Task.Run(() => scanner.ScanDetailed(options, cancellationToken: cancellationToken), cancellationToken);
        if (result.Statistics.Failed > 0)
        {
            throw new InvalidOperationException(LocalizationService.Current.Get(UiKeys.InternetSourceRefreshFailed));
        }

        var documents = result.Documents;
        SetSourceOwnership(documents, owner, address, credentials.Anonymous);
        if (result.UpdatedRemoteCredentials is { } updated)
        {
            if (CatalogPropertyProtection.CatalogPassword is null)
            {
                throw new CatalogProtectionPasswordRequiredException();
            }

            await SaveRemoteCredentialsAsync(documents[0], owner, address, updated, cancellationToken);
        }

        return documents;
    }

    private ScanTraversalOptions NetworkTraversal()
    {
        var settings = (AppOptionsDocumentRepository)repositories.For<AppOptionsDocument>();
        var exclusions = (ScanExclusionRuleDocumentRepository)repositories.For<ScanExclusionRuleDocument>();
        return ScanSettingsApplicator.BuildTraversalOptions(settings.GetOrCreateAppOptions(), exclusions.GetOrdered(),
            ScanSourceProfile.Network);
    }

    internal static async Task SaveConnectionAsync(IReadOnlyList<CatalogDocument> documents,
        RemoteScanOptions options, CancellationToken cancellationToken, RemoteCredentials? updatedCredentials = null,
        string? existingOwner = null)
    {
        if (updatedCredentials is not null && CatalogPropertyProtection.CatalogPassword is null)
        {
            throw new CatalogProtectionPasswordRequiredException();
        }

        var root = documents[0];
        var location = RemoteLocationParser.Parse(options.Address);
        var tls = location.TlsMode.ToString().ToLowerInvariant();
        var address = location.Scheme is "ftp" or "ftps" ? $"{location.PublicUrl}?tls={tls}" : location.PublicUrl;
        var owner = existingOwner ?? root.Id;
        var credentials = updatedCredentials ?? new RemoteCredentials(options.Username, options.Password, options.Anonymous,
            options.AuthMethod, options.KeyFilePath, options.KeyFilePassphrase, options.Domain);
        SetSourceOwnership(documents, owner, address, credentials.Anonymous);
        await SaveRemoteCredentialsAsync(root, owner, address, credentials, cancellationToken);
    }

    private static void SetSourceOwnership(IReadOnlyList<CatalogDocument> documents,
        string owner, string address, bool anonymous)
    {
        var root = documents[0];
        root.Properties[InternetSourceRefreshSettings.AddressKey] = address;
        root.Properties[InternetSourceRefreshSettings.AnonymousKey] = anonymous;
        foreach (var document in documents)
        {
            document.Properties[InternetSourceRefreshSettings.OwnerKey] = owner;
            document.Properties[InternetSourceRefreshSettings.EntryNameKey] = document.Name;
        }
    }

    private static async Task SaveRemoteCredentialsAsync(CatalogDocument root, string owner, string address,
        RemoteCredentials credentials, CancellationToken cancellationToken)
    {
        var purpose = InternetSourceCredentialsPurpose(owner, address);
        if (!credentials.Anonymous &&
            (CatalogPropertyProtection.CatalogPassword ?? CatalogPropertyProtection.DefaultPassword) is not null)
        {
            root.Properties[InternetSourceRefreshSettings.EncryptedConnectionKey] = await Task.Run(() =>
                CatalogPropertyProtection.Protect(InternetSourceRefreshSettings.EncryptedConnectionKey,
                    JsonSerializer.Serialize(credentials)), cancellationToken);
            return;
        }

        var plaintext = JsonSerializer.SerializeToUtf8Bytes(credentials);
        try
        {
            var encrypted = credentials.Anonymous
                ? SHA256.HashData(purpose)
                : await Task.Run(() => OAuthDataProtectorFactory.Create().Protect(plaintext, purpose), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            root.Properties[InternetSourceRefreshSettings.EncryptedConnectionKey] = Convert.ToBase64String(encrypted);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static async Task<RemoteCredentials?> ReadInternetSourceCredentialsAsync(
        CatalogDocument folder, string owner, string address, bool anonymous, CancellationToken cancellationToken)
    {
        byte[] encrypted;
        if (InternetSourceRefreshSettings.TryReadEncryptedConnection(folder.Properties, out var saved))
        {
            if (saved is not string { Length: > 0 } ciphertext)
            {
                return null;
            }

            if (CatalogPropertyProtection.IsEncrypted(ciphertext))
            {
                var decoded = await Task.Run(() => CatalogPropertyProtection.Read(
                    InternetSourceRefreshSettings.EncryptedConnectionKey, ciphertext), cancellationToken);
                return decoded is string text && !ReferenceEquals(decoded, ciphertext)
                    ? JsonSerializer.Deserialize<RemoteCredentials>(text)
                    : null;
            }

            encrypted = Convert.FromBase64String(ciphertext);
        }
        else
        {
            var path = InternetSourceCredentialsPath(owner);
            if (!File.Exists(path))
            {
                return null;
            }

            encrypted = await File.ReadAllBytesAsync(path, cancellationToken);
        }

        var purpose = InternetSourceCredentialsPurpose(owner, address);
        if (anonymous)
        {
            return encrypted.AsSpan().SequenceEqual(SHA256.HashData(purpose))
                ? new RemoteCredentials(null, null, true)
                : null;
        }

        var plaintext = await Task.Run(() => OAuthDataProtectorFactory.Create().Unprotect(encrypted, purpose), cancellationToken);
        try
        {
            return JsonSerializer.Deserialize<RemoteCredentials>(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static byte[] InternetSourceCredentialsPurpose(string owner, string address) =>
        Encoding.UTF8.GetBytes($"SkyCD.InternetSource:{owner}:{address}");

    private static string InternetSourceCredentialsPath(string owner) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyCD", "InternetSources",
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(owner))) + ".credential");
}
