# Plugin SDK Contracts (vNext)

Project structure and role folders are described in [plugin-project-layout.md](plugin-project-layout.md).

## The `SkyCD.SDK` package

`SkyCD.SDK` is the single, versioned library a third-party author references for
core-to-plugin contracts. It is produced by [SkyCD/SkyCD.SDK](https://github.com/SkyCD/SkyCD.SDK) (assembly and NuGet package id `SkyCD.SDK`, and the same
root for every contract namespace: `SkyCD.SDK.*`). See
[sdk-versioning-policy.md](sdk-versioning-policy.md) for the versioning rules. Follow the [SDK installation guide](https://github.com/SkyCD/SkyCD.SDK#install)
to configure the GitHub Packages feed and install the current alpha.

The package contains only the plugin-authoring surface:

- lifecycle and identity: `IPlugin`, `IPluginCapability`, `PluginIdAttribute`, `MinHostVersionAttribute`, `MaxHostVersionAttribute`;
- the capability contracts under `Capabilities/**` and the host services plugins call back into
  (`ICatalogCollection`, `IHostCommandApi`, `IPluginDatabaseService`);
  plugin translations use constructor-injected `ITranslationService`, while the host localizer lives in `SkyCD.UI.Localization`;
- the request/result/descriptor models exchanged across those contracts.

The package deliberately contains **no third-party implementation helper types**. SkiaSharp, XmpCore, Avalonia and
host-internal packages must not appear in its dependency list, and no helper from `Plugins/Shared`
(XMP/Skia readers, the temp database, encodings, export formatting, package-path rules) is part of the SDK
public API. The SDK uses `SkyCD.IO.FileSystem` for shared metadata range reads and inherits its
GirCore platform dependencies. Preview rendering, media-metadata/XMP parsing and temp-workspace handling are reached through
host service contracts implemented by the host, not by copied helper source.

## Capability logging

Request `Microsoft.Extensions.Logging.ILogger` in the capability's public constructor.
The desktop and CLI hosts supply a logger under `SkyCD.Plugins.<plugin ID>`, using the
host's logging filters. Constructor diagnostics can be emitted during discovery, including
for plugins that are disabled. Keep construction limited to initialization.

Plugins built against the custom SDK logger must change their constructor parameter to the
Microsoft interface, replace `PluginLogLevel` with `LogLevel`, and use `IsEnabled` in place
of `MinimumLevel` checks. Rebuild the plugin against the updated contract before installing it.
See the [SDK migration guide](https://github.com/SkyCD/SkyCD.SDK#services-storage-and-diagnostics).

## Contract boundaries

- `SkyCD.SDK`: core-to-plugin contracts — the services the host guarantees and the core pipelines
  plugins join.
- A public contract published by the providing plugin's repository covers plugin-to-plugin seams.
  The provider owns and versions the contract. The host gives the provider and consumer a shared
  assembly identity for provisioning.
- `src/`: application internals only. Nothing under `src/` is a plugin reference.

GenDesc uses the SDK's `ITranslationService` to enumerate configured automatic translators and route
requests to the translator selected in its Options page. Providers implement `IAutomaticTranslatorCapability`.

## Plugin-to-plugin capability provisioning

A consumer declares each provider with `[assembly: RequiredPlugin("provider.id")]` and requests
`IPluginServiceContainer` in its capability constructor.

- The container resolves typed capability services and named services from enabled declared dependencies
  in declaration order. Resolve services when performing work after activation. Missing services return null.
- A consumer remains inactive if a required provider is missing, disabled or itself gated.
- A requirement chain that contains a cycle leaves every plugin in the cycle inactive. Options reports the
  missing provider as an unavailable dependency and keeps the consumer disabled until it is enabled.

## Base Lifecycle
- `IPlugin`
  - `Descriptor` metadata (`Id`, `Version`, `MinHostVersion`)
  - `OnLoadAsync`
  - `OnInitializeAsync`
  - `OnActivateAsync`
  - `DisposeAsync`

## Protected catalog properties

A capability that generates sensitive catalog values can implement
`IHasSecretProperties` and return their stable, plugin-specific names in
`SecretPropertiesNames`. The host protects these values before catalog storage
and serialization. Keep credentials and session data in the declared property
values so the host can protect them together.

A format with a custom payload can request `IEncryptedPropertyService` in its
constructor. During a write, call `Prepare` with the stored property name and
value. During a read, use `Parse` with that same name. When
`IsPropertyEncrypted` returns true for the result of `Parse`, keep the returned
envelope so the catalog can be unlocked later.

## Capability Interfaces
- `IFileReader`, `IFileWriter`, and `IFileExporter`
  - Declares supported formats (`FileFormatDescriptor`)
  - Read and write operations receive an `ICatalog`; readers populate the supplied catalog with items and catalog-level properties, and writers read its items and properties
- `IMenuPluginCapability`
  - `MenuContributions` and `ContextMenuContributions` return `IPositionedMenuItem` instances. `Location` identifies an existing host menu, and an empty location places the item at the root of its surface. `Order` orders attachments to that location.
  - `IMenuItem.Submenus` supplies ordered nested commands, each with a localized title and optional icon and separators.
  - `IsEnabledAsync`, `IsVisibleAsync`, and `ExecuteAsync` receive the active catalog and selected `CatalogItem` values. `IToggleableMenuItem.IsActivated` supplies checked state. The host resolves `IHostCommandApi` through plugin constructor injection for notifications.
- `IProvidesToolbar`
  - Supplies `IToolbar` instances with stable identifiers and ordered `IToolbarButton` commands.
  - Each button supplies its own localized title, description and optional encoded PNG or SVG icon. `IsEnabledAsync` and `ExecuteAsync` receive the active catalog and selected items, independently of menu contributions.
- `IModalPluginCapability`
  - Declares modal descriptors with size hints, permission requirements, and typed input/output contracts
  - Uses `ModalPayload` (`TypeId` + value) for input/output envelopes
- `IPluginConfigurationCapability` (`Capabilities.Configuration`)
  - The single mechanism for contributing pages to Tools > Options (`IPluginConfigurationPage`)
  - Contributes one or more pages; each page is rendered in the Options sidebar and owns its content
- `ICliPluginCapability`
  - Marker contract for plugin-provided CLI command classes
  - A command class declares its path with `[Command]`/`[Subcommand]` attributes and joins the
    shared command registry alongside the built-in commands; duplicate paths are rejected
  - Commands that can emit machine-readable output implement `ISupportsJsonOutput`; automation
    clients discover commands through `ICliCommandService` (`AvailableCommands`/`ExecuteAsync`)
- `IIndexWorkItemProvider` (`Capabilities.Indexing`)
  - Hooks into the host indexing sequence by contributing extra sources (`IndexWorkItem`) for one input,
    such as files stored inside an archive.
  - The host runs its existing metadata providers over every contributed item and disposes the provider's
    `IndexWorkItemSet` afterwards, so temporary files never outlive indexing, including on failure or cancellation.
  - Plugins return an empty set for inputs they do not handle; hosts never run contributed items without
    an enabled metadata provider.
- `IMetadataGatherer` (`Capabilities.Media`)
  - The single metadata contract for file scans, media-root scans, explicit lookup and descriptions.
    The retired file, local, media-target, online and description capability contracts are not part
    of the SDK.
  - `SourceId` and `DisplayName` identify the provider; `KnownHosts` lists domains recognized when
    an entry includes a URL. `IsOptIn` keeps the gatherer out of implicit scans and runs it only on
    explicit metadata requests.
  - `IsSupported` receives a `MetadataGatheringInput` describing the work: file facts (`FileName`,
    `Path`, `MimeType`, `FileExtension`, `GroupKey`), a bounded `Stream` or `OpenFileStream`, a
    `Path` for media sources, an `IndexSource` for archive indexing, an `IndexQueue` for contributed
    items and progress. Check input facts there and do I/O during gathering.
  - `GatherAsync` receives the same `MetadataGatheringInput` (including `Path` for paths or URLs) and an editable properties dictionary. The dictionary starts from the entry's
    current properties: write catalog fields (use `KnownPropertyKeys`) and preview images, and the
    host infers the value type (string, long, double, bool, DateTimeOffset or an encoded byte
    array). Return `MetadataGatheringResult.Skip` when intentionally declining the input and throw
    an exception when gathering fails.
  - For a media root, `Path` carries its address (filesystem path, device path, UNC path or URL).
    The editable properties include the catalog name (`KnownPropertyKeys.Name`) and other available
    catalog information. Gatherers determine source support and read their own persisted settings.
    The shared host metadata pipeline processes file and root gathering.
  - Every gatherer submits work to the same host queue, including archive items contributed through
    `IIndexWorkItemProvider`. Pending work runs in descending plugin priority, with arrival order
    breaking ties. Successful edits pass to later gatherers for that entry.
  - See [online metadata sources](online-metadata.md) for the shipped lookup plugins.
- For a provider that produces a catalog description on request, implement `IMetadataGatherer`,
  write `KnownPropertyKeys.Description` to the properties dictionary in
  `GatherAsync`. Set `IsOptIn` when the provider should run only on request, and use
  the existing metadata dictionary for thumbnails and the source stream for audio.
  The host stores the returned description with the other metadata facts.

## Metadata plugin priority

Use assembly metadata to set one priority for the plugin:

```csharp
using System.Reflection;

[assembly: AssemblyMetadata("SkyCD.Metadata.Priority", "100")]
```

Higher values run first for every metadata path: stream-based and local-path file metadata, media
root metadata, online metadata, and indexing work-item providers. Description generation uses
priority to choose the default implementation when no available implementation was selected. An
explicit selection takes precedence.

When the setting is absent or invalid, gatherers use `GatheringPriority`, which defaults to zero.
Indexing work-item providers also default to zero. Equal priorities keep each pipeline's existing
tie-breaker.

## Plugin replacement

A plugin that splits or supersedes another plugin declares the old plugin IDs as assembly metadata:

```csharp
[assembly: AssemblyMetadata("SkyCD.Plugin.Replaces", "skycd.old-plugin-id")]
```

Discovery suppresses the replaced plugin only when installed replacements serve every online
metadata source the replaced plugin provides; a partial install keeps the old plugin active so no
provider is lost. The saved enabled state of the replaced plugin is carried over to replacements
that have no explicit choice, and the replaced plugin is hidden from Options while a replacement
stays installed. Removing the replacement makes the old plugin visible and available again.

## Plugin document storage

Inject `IPluginDatabaseService` for application-wide records such as trusted remote host keys or ACP agent settings.
Each model implements `IModel<TId>` with a stable identifier. Catalogs and catalog items retain string identifiers.
Use `GetSettingsCollection<TSettings, TId>()` to retrieve the single settings record scoped to the owning plugin,
`GetCollection<TRecord, TId>(name)` for named persistent collections and `CreateTemporaryCollection<TRecord, TId>(name)`
for operation-local records. The host namespaces persistent storage by plugin identity and preserves existing string keys.
All collections support `IQueryableCollection<T, TId>`, typed lookups and `Changed` notifications after successful writes.
Keep the settings collection handle for the subscription lifetime and subscribe to its `Changed` event to update running capabilities after a committed change.
Use `ICatalogCollection` for catalog records and the host-issued write token for live-source folder mutations.

Inject `IMimeTypeCollection` for the host’s effective MIME mappings. Each `MimeTypeMapping` has the MIME type as its identifier and a read-only list of extensions.
Use the collection indexer, `FindById`, or LINQ queries. `AsDictionary()` captures an `IReadOnlyDictionary<string, string[]>` of detached extension arrays.
Subscribe to `Changed` to observe committed host overrides and plugin discovery changes.

## Embedded Options configuration (SDK 3.0.0-alpha.103)

- Plugins implement `IPluginConfigurationCapability.ConfigurationPages`, a dictionary of `IPluginConfigurationPage`
  instances keyed by stable local IDs. Pages supply their title, group, order and navigation. The host qualifies IDs
  with the owning plugin ID.
- `CreatePageAsync` returns an isolated `IPluginConfigurationPageInstance`. Its `Content` is an embeddable Avalonia
  `Control` created on the UI thread, and the same page instance is retained during navigation and filtering.
- The host validates every visited, enabled and changed page with `ValidateAsync` before committing any changed page.
  The plugin instance presents its validation errors, owns persistence through `CommitAsync`, and clears `IsChanged`
  after a successful commit. On disposal the default implementation calls `AbortAsync` for uncommitted changes.
- Live sources implement `CreateConfigurationAreaAsync` and always return an `ILiveSourceConfigurationArea`.
  The host validates it and reads its typed `Configuration` property, protecting declared credentials before storing
  the model on the new catalog folder and registering the source.

## Testing a standalone plugin

Add `SkyCD.Testing` from the SkyCD GitHub Packages NuGet feed to the plugin's test project.
Run the tests with `dotnet test` from the plugin repository. The package provides SDK-based
assembly metadata checks, a recording host command API, temporary workspaces, and an in-memory
media source. The Web Browser repository uses it to test URL handling and command notifications.

A plugin that owns a plugin-to-plugin contracts package keeps it beside the plugin project as
`<PluginId>.Contracts`. Its test project references the sibling source project to check the contract
before the first package is published.

## Navigation into contributed pages (SDK 3.0, #2772)

Request `IUserInterfaceService` from `SkyCD.SDK.Services` in the plugin capability constructor.
The service also exposes `AvailableDetailsColumns` for enabled contributed search fields and disposable status-bar operations.
Look up a page in `AvailableConfigurationPages` using its qualified `plugin:pluginId/pageId` key and call
its `OpenAsync` method. The desktop host selects that page in Options and the task completes when Options closes.
Any enabled plugin may use the registry to open another plugin's configuration page.

- Other feature code reads host state through SDK contracts (for example `ILocationApi.IsCatalogOpen`) and
  renders its own empty/unavailable states; the host stays feature-agnostic.

See [the Locations plugin](https://github.com/SkyCD/SkyCD.Plugin.Feature.Locations/blob/main/src/SkyCD.Plugin.Feature.Locations/LocationsPlugin.cs) and
[the standalone Loans plugin](https://github.com/SkyCD/SkyCD.Plugin.Feature.Loans) for reference implementations.

## Catalog data-loss preflight (SDK 3.0)

Before writing a catalog, the host asks the routed writer what the target format cannot represent and
shows a confirmation dialog when anything would be lost. Declining never creates, truncates or replaces
the file.

- `IFileWriter.AssessDataLossAsync(fileName, catalog, cancellationToken)` receives a catalog
  for the output and returns the data-loss items. The default implementation returns an
  empty list. Implementations access entries through `ICatalog.Items`, a queryable
  collection, and can filter, count and project data directly in the catalog store.
- `IFileWriter.WriteAsync(destinationPath, catalog, cancellationToken)` receives the
  same catalog selection, with protected properties prepared for writing. Catalog-wide properties are
  available from `ICatalog.Properties`, while catalog entries are exposed through
  the queryable `ICatalog.Items` collection.
- Each `FileFormatDataLossItem` has `Category`, `Name`, `AffectedCount` and an optional `Sample`.
- Get the active catalog with `ICatalogCollection.Active` or look up an opaque identifier
  through `FindById` or the indexer to work with a named catalog. Call `CreateTemporary()`
  to prepare a temporary selection. Dispose catalogs when finished. Temporary working catalogs
  are removed on disposal. `ICatalogCollection` and `ICatalog.Items` share the queryable
  `ICatalogQueryableCollection<T>` base, which extends `IQueryable<T>` and `ICollection<T>` and provides
  `FindById`, `FindByIdAsync` and `GetAll`. `ICatalog.Items` exposes mutations as `UpsertAsync`, `DeleteAsync` and `ReplaceAsync`.
- Categories come from `FileFormatDataLossCategories` (`entries`, `collections`, `statuses`, `loans`,
  `borrowers`, `scanExclusions`, `aiScanExclusions`). Entry item names come from
  `FileFormatDataLossFields`; custom property losses use one item per key named `property:<key>`.
  Older provider builds that emit English display labels are shown verbatim; upgrading the provider
  to the current SDK canonical identifiers restores host localization without catalog migration.
- Feature plugins keep catalog- or item-level data in properties with registered models; the selected
  writer reports values the target format cannot preserve in `AssessDataLossAsync`.
- The host dialog localizes categories and fields, groups items with counts and examples, and defaults to
  "No, Do Not Save" (Esc closes without writing).
- Catalog-wide properties travel on `ICatalog.Properties`; mutate that collection and call
  `ICatalog.SaveAsync()` to persist changes. Formats that preserve them serialize these properties
  alongside records; see [json-catalog.md](json-catalog.md).
- `ICatalog` and `CatalogItem` implement `ICatalogObject` (`Id`, `Properties` and `SaveAsync`).
  `ICatalog.FileName` is the file name of the catalog file the catalog represents, or null when it
  has no backing file, such as a new, temporary or independent catalog. File-format read, assessment
  and write catalogs expose the target file name. `ICatalog.FileFormatId` is the ID of the file
  format that will be used to save the open catalog, or null when no backing file or format is known;
  the displayed catalog reports the active format after the catalog is opened or saved, and
  temporary, independent and unknown-format snapshot catalogs return null. File-format readers expose
  the reader format, and save assessment and write catalogs expose the resolved save format.
  `ICatalog.HasUnsavedChanges` reports whether the displayed catalog has item or catalog property
  edits that have not been saved to its backing file; temporary, independent and file-format snapshot
  catalogs return false.
  For an item obtained from a writable host catalog, mutate `Properties` and call
  `CatalogItem.SaveAsync()` to persist only the changed properties; the item's snapshot fields
  stay read-only. Items supplied to readers, writers or assessment views are not bound to a
  writable catalog and reject `SaveAsync()` with `NotSupportedException`. A stale or disposed
  catalog rejects the save.

## Catalog item Properties tabs

Implement `ICatalogItemPropertiesTab` for a contributed tab and return an isolated
`ICatalogItemPropertiesTabInstance` for each Properties session. The host validates every
changed tab before committing any of them. Core and plugin tab instances share the same
confirmation lifecycle. Read-only tabs can use the default change tracking and validation.

Await active-catalog `CatalogItem.SaveAsync()` and `ExecuteUpdateAsync()` calls within the
instance's `CommitAsync()` to include those item property changes in the shared undoable
Properties operation. If a later tab fails to commit, the host keeps completed catalog
changes in the same pending undo group during a retry and reverts them when the dialog is
cancelled. Independent catalogs, app plugin storage, and external services have their own
persistence lifecycles. Keep draft-only resource cleanup in `AbortAsync()` or disposal.

## Plugin icon (SDK 3.0)

Options → Plugins shows one 24 px icon slot in the installed list and in the plugin details header.
Every plugin library ships its own icon inside the assembly, so the icon travels with the DLL to the
build output, the install folder and the NuGet package.

Add `Assets/icon.ico` to the plugin project and embed it under the fixed logical name:

```xml
<ItemGroup>
  <EmbeddedResource Include="Assets/icon.ico" LogicalName="SkyCD.Plugin.Icon.ico" />
</ItemGroup>
```

First-party projects get that item from `Plugins/Directory.Build.props` automatically. Their ICO files
contain 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96 and 256 px images. The CI icon check
verifies the ICO and its sizes.

- The ICO must be at most 256 KiB and contain at least one PNG-encoded frame; the host displays its
  largest square PNG frame. Separate PNG files are unnecessary.
- Use full-color artwork with transparency and enough edge contrast to read on both light and dark themes.
  The host displays the image's original colors.
- Discovery reads the resource from the plugin assembly; there is no attribute, no adjacent file and
  no assembly-name or capability fallback. A plugin without the resource shows the neutral puzzle
  glyph.
- Marketplace catalog entries may declare a `Lucide:<Name>` or `ext:<extension>` key so the browse row
  has an icon before the package is installed; see [marketplace-catalog.md](marketplace-catalog.md).

## Runtime Discovery
- Runtime scans assemblies for concrete capability classes with exactly one public constructor.
  It can be parameterless or accept services by their SDK contract types. Supported services include
  `IPluginIconResolver`, `IHttpClientService`, `INetworkAvailability`, and `IPluginDatabaseService`.
  Keep helper constructors non-public. In headless hosts, the dialog service declines to open windows
  and returns Cancel for confirmation requests.
- For custom modal content, use the close callback passed to the `createContent` argument of `ShowAsync`.
  Pass the selected `QuestionResult` to close the modal and return it from `ShowAsync`.
  Window dismissal and unavailable hosts return `QuestionResult.Cancel`.
- Identity and version constraints come from assembly metadata; no manifest is required.
- Compatibility gate: plugin loads only when `HostVersion >= MinHostVersion`.
- Capabilities are discovered by implemented interfaces deriving from `IPluginCapability`.
- Ownership and account providers use the same discovery, compatibility,
  enabled-state, and registration paths as file format capabilities.
- A class can implement several capability interfaces. Discovery constructs it once,
  and `DiscoveredPlugin.RegisterPluginServices` registers that same instance for each
  capability interface. A plugin assembly can also contain separate capability classes.
- Hosts retrieve enabled capabilities with `PluginManager.GetCapabilities<TCapability>()`
  or resolve registered capability interfaces from the existing container.

## Guardrails
- Host executes menu commands through `MenuExtensionService` with timeout and exception isolation.
- Plugin exceptions are converted to result failures and should not crash the host UI thread.
- Host executes modals through `ModalExtensionService` with permission checks, typed payload validation, timeout/cancellation propagation, and reentrancy guards.
- Host executes CLI plugin handlers with timeout and exception isolation, including deterministic command collision checks.

## Sample Plugin

Run plugin behavior tests from the standalone repository with `dotnet test`. SkyCD's test
suite uses fixture capabilities to test the host surfaces exposed by the SDK. The
[shared release workflow](shared-release-workflow.md) runs the plugin's own tests and checks
installation of the selected package in SkyCD.

Host CI uses the in-repository configuration fixture for discovery, localization and Options
integration. Plugin-specific Loans UI conformance checks can be run on demand with a compatible
Loans source checkout by passing its project path to the host test project:

```sh
dotnet test tests/SkyCD.UI.Tests/SkyCD.UI.Tests.csproj -c Release \
  -p:SkyCDLoansTestProject=/path/to/Loans/src/SkyCD.Plugin.Feature.Loans/SkyCD.Plugin.Feature.Loans.csproj \
  -p:SkyCDHostRoot="$PWD" --filter FullyQualifiedName~OptionsContributedPageLayoutTests
```

- [JSON catalog export](https://github.com/SkyCD/SkyCD.Plugin.FileFormat.Json.Export) compiles against the `SkyCD.SDK` package and demonstrates `IFileExporter`.
- [Sample Modal](https://github.com/SkyCD/SkyCD.Plugin.Sample.Modal) demonstrates modal registration and typed request/response payload contracts (`IModalPluginCapability`).
- [Sample Configuration](https://github.com/SkyCD/SkyCD.Plugin.Sample.Config) demonstrates embedded Options drafts (see above).

## Catalog action log

Accept `IActionLogCollection` in a plugin capability constructor to query the application's read-only action log. The collection implements `IQueryableCollection<IActionLogItem, Guid>`. Each record has a unique Guid action ID, affected model type and item ID, UTC timestamp with an explicit offset and microsecond precision, plugin ID (null for host actions), collection name, and a typed `ActionLogOperation` value (Created, Replaced, Deleted, or Updated). Use LINQ filters and ordering to query the audit history, and subscribe to `Changed` to receive newly committed entries. Entries share the transaction with the mutation and persist after a catalog closes.

A live source item stores its original source identifier in `Properties[KnownPropertyKeys.LiveSourceRecordId]` (`skycd.live_source_record_id`). The plugin supplies a stable catalog item ID and the source folder ID as the parent when creating the item.
