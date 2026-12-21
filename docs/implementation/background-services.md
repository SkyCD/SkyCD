# In-process background work

Core’s `AppBackgroundServiceHost` owns the desktop application's workers and drains them in reverse
attachment order at shutdown, with a five-second total timeout by default.

## Plugin tasks

Implement `SkyCD.SDK.Plugins.IBackgroundTask` on a class separate from plugin capabilities.
`RunAsync` returns the lifetime of one run, and the host cancels it when its registration ends.
A positive `RescheduleInterval` sets the delay in seconds after a run completes or fails. Zero runs
once per attachment. The host logs a task failure and continues running the other tasks.

SkyCD discovers public standalone task classes in the plugin assembly. A capability in the same assembly
can receive the discovered task instance through its constructor to share settings and status.
The MCP Options capability uses this to share listener state with the task that runs the server.

For work scoped to a catalog folder, implement `ILiveSourceCapability.CreateBackgroundTasks`. The app calls it
after registering the folder, attaches the returned instances to the shared host, and stops them
before unregistering the folder. These task classes can be internal. Motion Detector and Purchase
Inbox use this hook to generate catalog items. The SDK supplies a default hourly task for Internet
source folders that enable automatic refresh. Providers can override the default tasks and intervals.

## Host services

Host components that provide explicit start and stop operations implement
`SkyCD.Core.BackgroundServices.IAppBackgroundService`. Declare startup services when creating
`AppBackgroundServiceHost` or attach them as their resources become available. Per-folder
`ILiveSourceCapability` registration uses this lifecycle to keep its catalog write token scoped to that folder.
