# In-process background services

SkyCD runs long-lived work such as the MCP listener and live synchronization inside the desktop
process. Both host and plugin workers implement `SkyCD.SDK.Capabilities.IBackgroundService`.
The [MCP plugin](https://github.com/SkyCD/SkyCD.Plugin.Feature.MCP) supplies the listener,
owns its settings and retrieves registered commands through the SDK CLI command service.

```csharp
public interface IBackgroundService : IPluginCapability
{
    Task StartAsync(CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
}
```

`AppBackgroundServiceHost` owns the registered services. It starts them in registration order
on a background context, and on shutdown stops them in reverse order with a bounded total drain
timeout (5 seconds by default). Start and stop failures are logged per service and never prevent
application exit. The host is drained from `App.OnShutdownRequested` before the DI container is
disposed; `App.Exit` remains a last-resort cleanup path.

## Plugin workers

SkyCD attaches enabled plugin workers after loading their settings. It detaches them when the
plugin is disabled or replaced. `ILiveSource` extends the same interface. The catalog host
attaches the provider before registering its folders and detaches it after unregistering them.
Providers can use the default start and stop hooks if all their work belongs to individual folders.

## Host workers

1. Implement `IBackgroundService`. Have `StartAsync` return once startup completes and
   honor the cancellation token in `StopAsync`.
2. Register the singleton in `App.CreateAppServiceProvider` and pass it to the
   `AppBackgroundServiceHost` registration:

```csharp
registrator.Register<LiveSyncService>(Reuse.Singleton);
registrator.RegisterDelegate<AppBackgroundServiceHost>(static resolver =>
    new AppBackgroundServiceHost(
        [resolver.Resolve<LiveSyncService>()],
        resolver.Resolve<ILogger<AppBackgroundServiceHost>>()), Reuse.Singleton);
```

Order in that array is start order; stop order is its reverse. No shutdown code changes are needed.

## When not to use it

- Do not model OS services, daemons or LocalSystem processes here.
- Do not run work that must continue after the app exits; that needs an out-of-process agent with
  IPC, authentication and single-writer database ownership.
- Do not hide failures: let the service throw or log through `ILogger`, and keep `StopAsync`
  bounded so a stuck listener cannot delay shutdown past the drain timeout.
