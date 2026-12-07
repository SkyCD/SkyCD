using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using Microsoft.Extensions.Logging.Abstractions;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.Core.DependencyInjection.Registrators;
using SkyCD.Core.OAuth;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.OAuth;
using SkyCD.Plugin.Runtime.Discovery;
using SkyCD.SDK.Plugins;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class OAuthTests
{
    private static OAuthProvider Provider(string clientId = "public-client", string host = "provider.example") => new()
    {
        Id = "provider",
        ClientId = clientId,
        AuthorizationEndpoint = new Uri($"https://{host}/authorize"),
        TokenEndpoint = new Uri($"https://{host}/token"),
        Scopes = ["read", "offline_access"]
    };

    [Fact]
    public async Task Login_UsesStatePkceAndEncodedForm_ThenReusesToken()
    {
        var browser = new Browser();
        var handler = new TokenEndpoint();
        using var http = new HttpClient(handler);
        var service = new OAuthService(http, new MemoryStore(), browser, TimeProvider.System).ForPlugin("plugin");
        await service.LoginAsync(Provider(), "first");
        var authorization = Query(browser.AuthorizationUri!);
        var request = Query(new Uri("https://example.test/?" + handler.Forms.Single()));
        Assert.Equal("code", authorization["response_type"]);
        Assert.Equal("S256", authorization["code_challenge_method"]);
        Assert.Equal("read offline_access", authorization["scope"]);
        Assert.Equal("public-client", request["client_id"]);
        Assert.Equal("authorization_code", request["grant_type"]);
        Assert.Equal("code+with&symbols", request["code"]);
        Assert.Equal(authorization["redirect_uri"], request["redirect_uri"]);
        Assert.InRange(request["code_verifier"].Length, 43, 128);
        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(request["code_verifier"])))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Equal(challenge, authorization["code_challenge"]);
        Assert.Equal("access-1", await service.GetAccessTokenAsync(Provider(), "first"));
        Assert.Single(handler.Forms);
    }

    [Theory]
    [InlineData("wrong-state")]
    [InlineData("duplicate-state")]
    [InlineData("wrong-path")]
    [InlineData("fragment")]
    public async Task InvalidCallbacks_NeverExchangeCode(string mode)
    {
        var handler = new TokenEndpoint();
        using var http = new HttpClient(handler);
        var service = new OAuthService(http, new MemoryStore(), new Browser(mode), TimeProvider.System).ForPlugin("plugin");
        var error = await Assert.ThrowsAsync<OAuthException>(() => service.LoginAsync(Provider(), "account"));
        Assert.Equal(OAuthFailure.InvalidCallback, error.Failure);
        Assert.Empty(handler.Forms);
    }

    [Fact]
    public async Task DeniedAuthorization_IsSanitizedAndDoesNotSaveSession()
    {
        var handler = new TokenEndpoint();
        using var http = new HttpClient(handler);
        var service = new OAuthService(http, new MemoryStore(), new Browser("denied"), TimeProvider.System).ForPlugin("plugin");
        var error = await Assert.ThrowsAsync<OAuthException>(() => service.LoginAsync(Provider(), "account"));
        Assert.Equal(OAuthFailure.AuthorizationDenied, error.Failure);
        Assert.DoesNotContain("sensitive", error.ToString());
        Assert.Empty(handler.Forms);
        Assert.Empty(await service.GetAccountsAsync(Provider()));
    }

    [Fact]
    public async Task Refresh_IsSerialized_RotatesAndPreservesRefreshTokens()
    {
        var clock = new Clock();
        var handler = new TokenEndpoint();
        using var http = new HttpClient(handler);
        var coordinator = new OAuthService(http, new MemoryStore(), new Browser(), clock);
        var service = coordinator.ForPlugin("plugin");
        await service.LoginAsync(Provider(), "account");
        clock.Now = clock.Now.AddHours(2);
        var tokens = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => coordinator.ForPlugin("plugin").GetAccessTokenAsync(Provider(), "account")));
        Assert.All(tokens, token => Assert.Equal("access-2", token));
        Assert.Equal(2, handler.Forms.Count);
        Assert.Equal("refresh-1", Query(new Uri("https://example.test/?" + handler.Forms.Last()))["refresh_token"]);
        clock.Now = clock.Now.AddHours(2);
        handler.OmitRefreshToken = true;
        await service.GetAccessTokenAsync(Provider(), "account");
        Assert.Equal("refresh-2", Query(new Uri("https://example.test/?" + handler.Forms.Last()))["refresh_token"]);
        clock.Now = clock.Now.AddHours(2);
        await service.GetAccessTokenAsync(Provider(), "account");
        Assert.Equal("refresh-2", Query(new Uri("https://example.test/?" + handler.Forms.Last()))["refresh_token"]);
    }

    [Fact]
    public async Task InvalidGrant_RemovesSession_TransientFailurePreservesIt()
    {
        var clock = new Clock();
        var handler = new TokenEndpoint();
        using var http = new HttpClient(handler);
        var service = new OAuthService(http, new MemoryStore(), new Browser(), clock).ForPlugin("plugin");
        await service.LoginAsync(Provider(), "account");
        clock.Now = clock.Now.AddHours(2);
        handler.Error = "server_error";
        Assert.Equal(OAuthFailure.TokenRequestFailed,
            (await Assert.ThrowsAsync<OAuthException>(() => service.GetAccessTokenAsync(Provider(), "account"))).Failure);
        Assert.Single(await service.GetAccountsAsync(Provider()));
        handler.Error = "invalid_grant";
        Assert.Equal(OAuthFailure.LoginRequired,
            (await Assert.ThrowsAsync<OAuthException>(() => service.GetAccessTokenAsync(Provider(), "account"))).Failure);
        Assert.Empty(await service.GetAccountsAsync(Provider()));
    }

    [Fact]
    public async Task InvalidGrantOnNonBadRequestStatus_RemovesSession()
    {
        var clock = new Clock();
        var handler = new TokenEndpoint();
        using var http = new HttpClient(handler);
        var service = new OAuthService(http, new MemoryStore(), new Browser(), clock).ForPlugin("plugin");
        await service.LoginAsync(Provider(), "account");
        clock.Now = clock.Now.AddHours(2);
        handler.Error = "invalid_grant";
        handler.ErrorStatus = HttpStatusCode.InternalServerError;
        Assert.Equal(OAuthFailure.LoginRequired,
            (await Assert.ThrowsAsync<OAuthException>(() => service.GetAccessTokenAsync(Provider(), "account"))).Failure);
        Assert.Empty(await service.GetAccountsAsync(Provider()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("not json")]
    [InlineData("{\"access_token\":\"sensitive\",\"token_type\":\"Bearer\",\"expires_in\":\"invalid\"}")]
    [InlineData("{\"access_token\":\"sensitive\",\"token_type\":\"other\",\"expires_in\":3600}")]
    public async Task MalformedTokenResponse_IsSanitized(string body)
    {
        using var http = new HttpClient(new TokenEndpoint { Body = body });
        var service = new OAuthService(http, new MemoryStore(), new Browser(), TimeProvider.System).ForPlugin("plugin");
        var error = await Assert.ThrowsAsync<OAuthException>(() => service.LoginAsync(Provider(), "account"));
        Assert.Equal(OAuthFailure.InvalidTokenResponse, error.Failure);
        Assert.DoesNotContain("sensitive", error.ToString());
    }

    [Fact]
    public async Task NonJsonTokenError_IsSanitized()
    {
        using var http = new HttpClient(new TokenEndpoint { Error = "server_error", Body = "sensitive provider body" });
        var service = new OAuthService(http, new MemoryStore(), new Browser(), TimeProvider.System).ForPlugin("plugin");
        var error = await Assert.ThrowsAsync<OAuthException>(() => service.LoginAsync(Provider(), "account"));
        Assert.Equal(OAuthFailure.InvalidTokenResponse, error.Failure);
        Assert.DoesNotContain("sensitive", error.ToString());
    }

    [Fact]
    public async Task Accounts_PluginsAndProviderConfigurations_AreIndependent()
    {
        using var http = new HttpClient(new TokenEndpoint());
        var coordinator = new OAuthService(http, new MemoryStore(), new Browser(), TimeProvider.System);
        var first = coordinator.ForPlugin("first-plugin");
        var second = coordinator.ForPlugin("second-plugin");
        await first.LoginAsync(Provider(), "personal");
        await first.LoginAsync(Provider(), "work");
        await second.LoginAsync(Provider(), "personal");
        Assert.Equal(2, (await first.GetAccountsAsync(Provider())).Count);
        Assert.Single(await second.GetAccountsAsync(Provider()));
        Assert.Empty(await first.GetAccountsAsync(Provider("changed-client")));
        Assert.Empty(await first.GetAccountsAsync(Provider(host: "changed.example")));
        await first.SignOutAsync(Provider(), "personal");
        Assert.Single(await first.GetAccountsAsync(Provider()));
        Assert.Single(await second.GetAccountsAsync(Provider()));
        Assert.Equal(OAuthFailure.LoginRequired,
            (await Assert.ThrowsAsync<OAuthException>(() => first.GetAccessTokenAsync(Provider(), "personal"))).Failure);
    }

    [Fact]
    public async Task Cancellation_DoesNotPublishSession()
    {
        using var http = new HttpClient(new TokenEndpoint());
        var service = new OAuthService(http, new MemoryStore(), new Browser(), TimeProvider.System).ForPlugin("plugin");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.LoginAsync(Provider(), "account", cts.Token));
        Assert.Empty(await service.GetAccountsAsync(Provider()));
    }

    [Fact]
    public async Task SameAccount_LoginTokenAndSignOut_AreMutuallyExclusive()
    {
        var store = new GatedStore();
        var browser = new Browser();
        using var http = new HttpClient(new TokenEndpoint());
        var coordinator = new OAuthService(http, store, browser, TimeProvider.System);
        await coordinator.ForPlugin("plugin").LoginAsync(Provider(), "account");
        var gate = store.Block("account");
        var holder = coordinator.ForPlugin("plugin").GetAccessTokenAsync(Provider(), "account");
        await store.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var login = coordinator.ForPlugin("plugin").LoginAsync(Provider(), "account");
        var signOut = coordinator.ForPlugin("plugin").SignOutAsync(Provider(), "account");
        await Task.Delay(200);
        Assert.False(login.IsCompleted);
        Assert.False(signOut.IsCompleted);
        Assert.Equal(1, browser.Calls);
        Assert.Equal(0, store.Deletes);
        gate.SetResult();
        Assert.Equal("access-1", await holder.WaitAsync(TimeSpan.FromSeconds(5)));
        await Task.WhenAll(login, signOut).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, browser.Calls);
        Assert.Equal(1, store.Deletes);
        Assert.Equal(0, coordinator.LockCount);
    }

    [Fact]
    public async Task DifferentAccountsAndPlugins_ProgressWhileAccountIsLocked()
    {
        var store = new GatedStore();
        using var http = new HttpClient(new TokenEndpoint());
        var coordinator = new OAuthService(http, store, new Browser(), TimeProvider.System);
        var service = coordinator.ForPlugin("plugin");
        await service.LoginAsync(Provider(), "account");
        var gate = store.Block("account");
        var holder = service.GetAccessTokenAsync(Provider(), "account");
        await store.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await service.LoginAsync(Provider(), "other").WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("access-2", await service.GetAccessTokenAsync(Provider(), "other").WaitAsync(TimeSpan.FromSeconds(5)));
        await service.SignOutAsync(Provider(), "other").WaitAsync(TimeSpan.FromSeconds(5));
        var otherPlugin = coordinator.ForPlugin("other-plugin");
        await otherPlugin.LoginAsync(Provider(), "account").WaitAsync(TimeSpan.FromSeconds(5));
        await otherPlugin.SignOutAsync(Provider(), "account").WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(holder.IsCompleted);
        gate.SetResult();
        Assert.Equal("access-1", await holder.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, coordinator.LockCount);
    }

    [Fact]
    public async Task CanceledWaiter_LeavesLockUsableAndCleansUp()
    {
        var store = new GatedStore();
        using var http = new HttpClient(new TokenEndpoint());
        var coordinator = new OAuthService(http, store, new Browser(), TimeProvider.System);
        var service = coordinator.ForPlugin("plugin");
        await service.LoginAsync(Provider(), "account");
        var gate = store.Block("account");
        var holder = service.GetAccessTokenAsync(Provider(), "account");
        await store.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var cts = new CancellationTokenSource();
        var waiter = service.SignOutAsync(Provider(), "account", cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, store.Deletes);
        Assert.Equal(1, coordinator.LockCount);
        gate.SetResult();
        Assert.Equal("access-1", await holder.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, coordinator.LockCount);
        Assert.Equal("access-1", await service.GetAccessTokenAsync(Provider(), "account").WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task FailureWhileHoldingLock_ReleasesItForQueuedCaller()
    {
        var store = new GatedStore();
        using var http = new HttpClient(new TokenEndpoint());
        var coordinator = new OAuthService(http, store, new Browser(), TimeProvider.System);
        var service = coordinator.ForPlugin("plugin");
        await service.LoginAsync(Provider(), "account");
        var gate = store.Block("account");
        var holder = service.GetAccessTokenAsync(Provider(), "account");
        await store.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var queued = service.GetAccessTokenAsync(Provider(), "account");
        gate.SetException(new IOException("storage failed"));
        await Assert.ThrowsAsync<IOException>(() => holder.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("access-1", await queued.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, coordinator.LockCount);
    }

    [Fact]
    public async Task ManyDistinctAccounts_DoNotRetainLocks()
    {
        using var http = new HttpClient(new TokenEndpoint());
        var coordinator = new OAuthService(http, new MemoryStore(), new Browser(), TimeProvider.System);
        await Task.WhenAll(Enumerable.Range(0, 500).Select(async index =>
        {
            var service = coordinator.ForPlugin("plugin-" + index % 5);
            var account = "account-" + index;
            await service.LoginAsync(Provider(), account);
            await service.GetAccessTokenAsync(Provider(), account);
            await service.SignOutAsync(Provider(), account);
        }));
        Assert.Equal(0, coordinator.LockCount);
    }

    [Fact]
    public async Task NoRefreshToken_UsesValidToken_ThenRequiresLoginAfterExpiry()
    {
        var clock = new Clock();
        using var http = new HttpClient(new TokenEndpoint { OmitRefreshToken = true });
        var service = new OAuthService(http, new MemoryStore(), new Browser(), clock).ForPlugin("plugin");
        await service.LoginAsync(Provider(), "account");
        clock.Now = clock.Now.AddSeconds(3590);
        Assert.Equal("access-1", await service.GetAccessTokenAsync(Provider(), "account"));
        clock.Now = clock.Now.AddSeconds(11);
        Assert.Equal(OAuthFailure.LoginRequired,
            (await Assert.ThrowsAsync<OAuthException>(() => service.GetAccessTokenAsync(Provider(), "account"))).Failure);
    }

    [Fact]
    public async Task ProviderOptions_AreEncoded_AndCannotOverrideProtocolFields()
    {
        using var http = new HttpClient(new TokenEndpoint());
        var browser = new Browser();
        var service = new OAuthService(http, new MemoryStore(), browser, TimeProvider.System).ForPlugin("plugin");
        var provider = new OAuthProvider
        {
            Id = "options",
            ClientId = "client",
            AuthorizationEndpoint = Provider().AuthorizationEndpoint,
            TokenEndpoint = Provider().TokenEndpoint,
            AuthorizationParameters = new Dictionary<string, string> { ["prompt"] = "select_account", ["login_hint"] = "user+test@example.test" }
        };
        await service.LoginAsync(provider, "account");
        Assert.Equal("user+test@example.test", Query(browser.AuthorizationUri!)["login_hint"]);
        foreach (var name in new[] { "state", "code_challenge", "client_id", "redirect_uri", "client_secret" })
        {
            provider = new OAuthProvider
            {
                Id = "options",
                ClientId = "client",
                AuthorizationEndpoint = Provider().AuthorizationEndpoint,
                TokenEndpoint = Provider().TokenEndpoint,
                AuthorizationParameters = new Dictionary<string, string> { [name] = "override" }
            };
            Assert.Equal(OAuthFailure.InvalidConfiguration,
                (await Assert.ThrowsAsync<OAuthException>(() => service.LoginAsync(provider, "account"))).Failure);
        }
    }

    [Fact]
    public void DefaultHostRegistration_ResolvesOAuthCoordinator()
    {
        using var container = new Container();
        new CommonRuntimeServiceRegistrator().RegisterServices(container);
        Assert.NotNull(container.Resolve<OAuthService>().ForPlugin("plugin"));
    }

    [Fact]
    public async Task InsecureEndpoint_IsRejectedBeforeBrowserOrNetwork()
    {
        using var http = new HttpClient(new TokenEndpoint());
        var service = new OAuthService(http, new MemoryStore(), new Browser(), TimeProvider.System).ForPlugin("plugin");
        var provider = new OAuthProvider
        {
            Id = "test",
            ClientId = "client",
            AuthorizationEndpoint = new Uri("http://example.test/authorize"),
            TokenEndpoint = new Uri("https://example.test/token")
        };
        Assert.Equal(OAuthFailure.InvalidConfiguration,
            (await Assert.ThrowsAsync<OAuthException>(() => service.LoginAsync(provider, "account"))).Failure);
    }

    [Fact]
    public async Task RealLoopbackBrowser_CompletesLoginAndClosesListener()
    {
        Uri? redirect = null;
        Task<(string StatusLine, string Body)>? callback = null;
        var browser = new SystemOAuthBrowser(authorization =>
        {
            var query = Query(authorization);
            redirect = new Uri(query["redirect_uri"]);
            var target = new Uri(redirect + "?code=browser-code&state=" + query["state"]);
            // A dedicated thread delivers the redirect even when other test assemblies saturate the
            // thread pool, which would otherwise delay the request past the login budget.
            callback = Task.Factory.StartNew(() => SendCallback(target),
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        });
        using var http = new HttpClient(new TokenEndpoint());
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var service = new OAuthService(http, new MemoryStore(), browser, TimeProvider.System).ForPlugin("plugin");
        await service.LoginAsync(Provider(), "account", timeout.Token);
        var (statusLine, body) = await callback!.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.Equal("HTTP/1.1 200 OK", statusLine);
        Assert.DoesNotContain("browser-code", body);
        Assert.Equal("access-1", await service.GetAccessTokenAsync(Provider(), "account"));
        Assert.Throws<SocketException>(() =>
        {
            using var probe = new TcpClient();
            probe.Connect(IPAddress.Loopback, redirect!.Port);
        });
    }

    [Fact]
    public async Task RealLoopbackBrowser_CancellationReleasesPort()
    {
        Uri? redirect = null;
        using var cts = new CancellationTokenSource();
        var browser = new SystemOAuthBrowser(uri => { redirect = new Uri(Query(uri)["redirect_uri"]); cts.Cancel(); });
        using var http = new HttpClient(new TokenEndpoint());
        var service = new OAuthService(http, new MemoryStore(), browser, TimeProvider.System).ForPlugin("plugin");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.LoginAsync(Provider(), "account", cts.Token));
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, redirect!.Port);
        listener.Start();
    }

    [Fact]
    public async Task DpapiPersistence_SurvivesRestart_EncryptsAndDetectsTampering()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Throws<OAuthException>(() => new WindowsOAuthDataProtector().Protect([1], [2]));
            return;
        }
        using var workspace = new TestWorkspace();
        var folder = workspace.GetPath(Guid.NewGuid().ToString("N"));
        var handler = new TokenEndpoint();
        var clock = new Clock();
        using var http = new HttpClient(handler);
        var first = new OAuthService(http, new ProtectedFileOAuthTokenStore(folder, new WindowsOAuthDataProtector()),
            new Browser(), clock).ForPlugin("plugin");
        await first.LoginAsync(Provider(), "account");
        var files = Directory.GetFiles(folder, "*.token", SearchOption.AllDirectories);
        Assert.Single(files);
        Assert.DoesNotContain("access-1", Encoding.UTF8.GetString(await File.ReadAllBytesAsync(files[0])));
        Assert.DoesNotContain("refresh-1", Encoding.UTF8.GetString(await File.ReadAllBytesAsync(files[0])));
        var restarted = new OAuthService(http, new ProtectedFileOAuthTokenStore(folder, new WindowsOAuthDataProtector()),
            new Browser(), clock).ForPlugin("plugin");
        Assert.Equal("access-1", await restarted.GetAccessTokenAsync(Provider(), "account"));
        Assert.Equal(["account"], await restarted.GetAccountsAsync(Provider()));
        clock.Now = clock.Now.AddHours(2);
        Assert.Equal("access-2", await restarted.GetAccessTokenAsync(Provider(), "account"));
        var bytes = await File.ReadAllBytesAsync(files[0]);
        bytes[^1] ^= 1;
        await File.WriteAllBytesAsync(files[0], bytes);
        Assert.Equal(OAuthFailure.SecureStorageUnavailable,
            (await Assert.ThrowsAsync<OAuthException>(() => restarted.GetAccessTokenAsync(Provider(), "account"))).Failure);
        await restarted.SignOutAsync(Provider(), "account");
        Assert.Empty(await restarted.GetAccountsAsync(Provider()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DiscoveredConstructor_ReceivesPluginScopedOAuthInDesktopAndHeadlessHosts(bool desktop)
    {
        const string fixtureName = "SkyCD.Plugin.Accounts.OAuthFixture.dll";
        using var workspace = new TestWorkspace();
        File.Copy(Path.Combine(AppContext.BaseDirectory, fixtureName), Path.Combine(workspace.Root, fixtureName));

        using var http = new HttpClient(new TokenEndpoint());
        var browser = new Browser();
        var coordinator = new OAuthService(http, new MemoryStore(), browser, TimeProvider.System);
        const string pluginId = "tests.runtime.oauth";
        var service = DiscoverOAuthService(workspace.Root, pluginId, coordinator, desktop);
        Assert.Empty(await service.GetAccountsAsync(Provider()));
        Assert.Null(browser.AuthorizationUri);

        await service.LoginAsync(Provider(), "account");

        Assert.Equal("access-1", await coordinator.ForPlugin(pluginId).GetAccessTokenAsync(Provider(), "account"));
        Assert.Empty(await coordinator.ForPlugin("other.plugin").GetAccountsAsync(Provider()));

        // Windows holds the assembly file until the collectible context is collected.
        if (OperatingSystem.IsWindows())
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IOAuthService DiscoverOAuthService(string directory, string pluginId, OAuthService coordinator, bool desktop)
    {
        using var container = new Container();
        new CommonRuntimeServiceRegistrator().RegisterServices(container);
        new PluginServiceRegistrator().RegisterServices(container);
        container.RegisterInstance(coordinator, ifAlreadyRegistered: IfAlreadyRegistered.Replace);
        var dialogs = new TestDialogApi();
        if (desktop)
        {
            container.RegisterInstance<IHostDialogService>(dialogs);
        }

        var assemblies = new AssembliesListFactory(NullLogger<AssembliesListFactory>.Instance);
        try
        {
            var assembly = Assert.Single(assemblies.BuildFromPaths([directory]));
            var plugin = container.Resolve<DiscoveredPluginFactory>().BuildFromAssembly(assembly);
            PluginServiceRegistrator.RegisterServices(container, [plugin], coordinator);

            Assert.Equal(pluginId, plugin.Id);
            var capability = Assert.Single(plugin.Capabilities);
            var capabilityType = capability.GetType();
            Assert.Same(capability, container.Resolve(capabilityType));
            Assert.Same(desktop ? dialogs : DiscoveredPluginFactory.HeadlessDialogService,
                capabilityType.GetProperty("Dialogs")!.GetValue(capability));
            return Assert.IsAssignableFrom<IOAuthService>(capabilityType.GetProperty("OAuth")!.GetValue(capability));
        }
        finally
        {
            foreach (var context in assemblies.LoadedContexts)
            {
                context.Unload();
            }
        }
    }

    private sealed class TestDialogApi : IHostDialogService
    {
        public Task<QuestionResult> ShowAsync(string title, int width, int height,
            Func<Action<QuestionResult>, object> createContent) => Task.FromResult(QuestionResult.Cancel);
    }

    [Fact]
    public async Task LegacyCallback_ReceivesHostOAuthService()
    {
        using var http = new HttpClient(new TokenEndpoint());
        var oauth = new OAuthService(http, new MemoryStore(), new Browser(), TimeProvider.System);
        using var container = new Container();
        var capability = new LegacyOAuthCapability();
        var plugin = new DiscoveredPlugin
        {
            Id = "test.oauth",
            Name = "OAuth plugin",
            FileName = "test.dll",
            Version = new Version(3, 0, 0),
            MinHostVersion = new Version(3, 0, 0),
            Capabilities = [capability]
        };
        PluginServiceRegistrator.RegisterServices(container, [plugin], oauth);
        var resolved = container.Resolve<IOAuthClient>();
        Assert.Same(capability, resolved);
        await capability.Service!.LoginAsync(Provider(), "account");
        Assert.Equal("access-1", await capability.Service.GetAccessTokenAsync(Provider(), "account"));
        Assert.Empty(await oauth.ForPlugin("other.plugin").GetAccountsAsync(Provider()));
    }

    private sealed class LegacyOAuthCapability : IOAuthClient
    {
        public IOAuthService? Service { get; private set; }
        public void InitializeOAuth(IOAuthService service) => Service = service;
    }

    [Fact]
    public void ThrowingInitialization_DoesNotCrashHostRegistration()
    {
        using var http = new HttpClient(new TokenEndpoint());
        using var container = new Container();
        PluginFailure? captured = null;
        void Capture(PluginFailure failure) => captured = failure;
        PluginFailure.Reported += Capture;
        try
        {
            var plugin = new DiscoveredPlugin
            {
                Id = "test.broken",
                Name = "Broken",
                FileName = "test.dll",
                Version = new Version(3, 0, 0),
                MinHostVersion = new Version(3, 0, 0),
                Capabilities = [new ThrowingOAuthCapability()]
            };
            PluginServiceRegistrator.RegisterServices(container, [plugin],
                new OAuthService(http, new MemoryStore(), new Browser(), TimeProvider.System));
            Assert.NotNull(captured);
            Assert.DoesNotContain("sensitive", captured.ToString());
        }
        finally { PluginFailure.Reported -= Capture; }
    }

    private sealed class ThrowingOAuthCapability : IOAuthClient
    {
        public void InitializeOAuth(IOAuthService service) => throw new OAuthException(OAuthFailure.InvalidConfiguration);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Browser(string mode = "normal") : IOAuthBrowser
    {
        public Uri? AuthorizationUri { get; private set; }
        public int Calls { get; private set; }
        public Task<Uri> AuthorizeAsync(Func<Uri, Uri> buildAuthorizationUri, int port, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            var redirect = new Uri("http://127.0.0.1:12345/oauth/callback");
            AuthorizationUri = buildAuthorizationUri(redirect);
            var state = Query(AuthorizationUri)["state"];
            var query = mode switch
            {
                "wrong-state" => "state=wrong&code=code",
                "duplicate-state" => $"state={state}&state={state}&code=code",
                "denied" => $"state={state}&error=access_denied&error_description=sensitive",
                _ => $"state={state}&code=code%2Bwith%26symbols"
            };
            return Task.FromResult(new Uri((mode == "wrong-path" ? "http://127.0.0.1:12345/wrong" : redirect.AbsoluteUri)
                + "?" + query + (mode == "fragment" ? "#fragment" : "")));
        }
    }

    private sealed class TokenEndpoint : HttpMessageHandler
    {
        public List<string> Forms { get; } = [];
        public string? Error { get; set; }
        public HttpStatusCode ErrorStatus { get; set; } = HttpStatusCode.BadRequest;
        public string? Body { get; init; }
        public bool OmitRefreshToken { get; set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https", request.RequestUri!.Scheme);
            Forms.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(Error is null ? HttpStatusCode.OK : ErrorStatus)
            {
                Content = new StringContent(Body ?? (Error is not null ? $"{{\"error\":\"{Error}\"}}"
                    : $"{{\"access_token\":\"access-{Forms.Count}\",\"token_type\":\"Bearer\",\"expires_in\":3600"
                    + (OmitRefreshToken ? "}" : $",\"refresh_token\":\"refresh-{Forms.Count}\"}}")))
            };
        }
    }

    private sealed class MemoryStore : IOAuthTokenStore
    {
        private readonly ConcurrentDictionary<(string Namespace, string Account), OAuthSession> _sessions = new();
        public Task<OAuthSession?> ReadAsync(string namespaceId, string accountId, CancellationToken cancellationToken)
            => Task.FromResult(_sessions.GetValueOrDefault((namespaceId, accountId)));
        public Task WriteAsync(string namespaceId, OAuthSession session, CancellationToken cancellationToken)
        { _sessions[(namespaceId, session.AccountId)] = session; return Task.CompletedTask; }
        public Task<IReadOnlyList<string>> GetAccountsAsync(string namespaceId, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<string>>(_sessions.Keys.Where(key => key.Namespace == namespaceId).Select(key => key.Account).ToArray());
        public Task DeleteAsync(string namespaceId, string accountId, CancellationToken cancellationToken)
        { _sessions.TryRemove((namespaceId, accountId), out _); return Task.CompletedTask; }
    }

    /// <summary>Holds reads of one account open so tests can observe which callers wait on its lock.</summary>
    private sealed class GatedStore : IOAuthTokenStore
    {
        private readonly MemoryStore _inner = new();
        private string? _blockedAccount;
        private TaskCompletionSource? _gate;
        public TaskCompletionSource ReadEntered { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Deletes;

        public TaskCompletionSource Block(string accountId)
        {
            _blockedAccount = accountId;
            ReadEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public async Task<OAuthSession?> ReadAsync(string namespaceId, string accountId, CancellationToken cancellationToken)
        {
            if (accountId == _blockedAccount && _gate is { } gate)
            {
                _gate = null;
                ReadEntered.SetResult();
                await gate.Task;
            }
            return await _inner.ReadAsync(namespaceId, accountId, cancellationToken);
        }

        public Task WriteAsync(string namespaceId, OAuthSession session, CancellationToken cancellationToken)
            => _inner.WriteAsync(namespaceId, session, cancellationToken);
        public Task<IReadOnlyList<string>> GetAccountsAsync(string namespaceId, CancellationToken cancellationToken)
            => _inner.GetAccountsAsync(namespaceId, cancellationToken);
        public Task DeleteAsync(string namespaceId, string accountId, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Deletes);
            return _inner.DeleteAsync(namespaceId, accountId, cancellationToken);
        }
    }

    private static (string StatusLine, string Body) SendCallback(Uri callbackUri)
    {
        using var client = new TcpClient();
        client.Connect(callbackUri.Host, callbackUri.Port);
        using var stream = client.GetStream();
        stream.Write(Encoding.ASCII.GetBytes(
            $"GET {callbackUri.PathAndQuery} HTTP/1.1\r\nHost: {callbackUri.Authority}\r\nConnection: close\r\n\r\n"));
        using var reader = new StreamReader(stream, Encoding.ASCII);
        var response = reader.ReadToEnd();
        var split = response.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        return split < 0
            ? (response.Split("\r\n")[0], string.Empty)
            : (response[..split].Split("\r\n")[0], response[(split + 4)..]);
    }

    private static Dictionary<string, string> Query(Uri uri) => uri.Query.TrimStart('?').Split('&').Select(part => part.Split('=', 2))
        .ToDictionary(pair => Uri.UnescapeDataString(pair[0].Replace('+', ' ')), pair => Uri.UnescapeDataString(pair[1].Replace('+', ' ')));
}
