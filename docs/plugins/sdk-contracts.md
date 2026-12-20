# Plugin SDK Contracts (vNext)

Project structure and role folders are described in [plugin-project-layout.md](plugin-project-layout.md).

## The `SkyCD.SDK` package

`SkyCD.SDK` is the single, versioned, dependency-free library a third-party author references for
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

The package deliberately contains **no third-party helper types**. SkiaSharp, XmpCore, Avalonia and
host-internal packages must not appear in its dependency list, and no helper from `Plugins/Shared`
(XMP/Skia readers, the temp database, encodings, export formatting, package-path rules) is part of the SDK
public API. Preview rendering, media-metadata/XMP parsing and temp-workspace handling are reached through
host service contracts implemented by the host, not by copied helper source.

## Capability logging

Request `SkyCD.SDK.Capabilities.Logging.ILogger` in the capability's public constructor.
The desktop and CLI hosts supply a logger under `SkyCD.Plugins.<plugin ID>`, using the
host's logging filters. Constructor diagnostics can be emitted during discovery, including
for plugins that are disabled. Keep construction limited to initialization.

To migrate callback-based plugins, remove the callback interface and method, request
the SDK logger in the constructor, and rebuild the plugin before installing it on
the upgraded host. See the [SDK migration guide](https://github.com/SkyCD/SkyCD.SDK#plugin-diagnostics).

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
  - Declares menu contributions and command execution
  - `MenuContributions` contributes main-menu entries (`File`, `Tools`) and legacy context-menu groups (any other `Location` acts as a submenu title in the browser and tree context menus)
  - `ContextMenuContributions` contributes browser/tree context-menu entries using `MenuContribution`; `Location` names the submenu, and an empty location places the item directly
  - Both surfaces share command ownership and execute through `ExecuteMenuCommandAsync` with `MenuCommandContext.HostApi`, so plugins call host through explicit public APIs only
- `IModalPluginCapability`
  - Declares modal descriptors with size hints, permission requirements, and typed input/output contracts
  - Uses `ModalPayload` (`TypeId` + value) for input/output envelopes
- `IPluginConfigurationCapability` (`Capabilities.Configuration`)
  - The single mechanism for contributing pages to Tools > Options (`PluginConfigurationDescriptor`)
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
    `MediaRoot` `MediaTarget`, an `IndexSource` for archive indexing, an `IndexQueue` for contributed
    items and progress. Check input facts there and do I/O during gathering.
  - `GatherAsync` receives a `MetadataTarget` (kind `Text`, `FilePath` or `Url` and its value), an
    editable properties dictionary and the same input. The dictionary starts from the entry's
    current properties: write catalog fields (use `KnownPropertyKeys`) and preview images, and the
    host infers the value type (string, long, double, bool, DateTimeOffset or an encoded byte
    array). Return `MetadataGatheringResult.Skip` when intentionally declining the input and throw
    an exception when gathering fails.
  - Media roots are passed through `MetadataGatheringInput.MediaRoot`: a `MediaTarget` carrying the
    medium `Kind` (`MediaTargetKind`: volume, optical disc, folder, file, network folder, network
    resource or plugin-filled source folder), a nullable `Location` (path, UNC path or URL), the
    root `Name` and the `Facts` the host already knows. A gatherer that serves several kinds accepts
    each of them in `IsSupported` and reads `Kind` and `Location` during gathering; captures are
    merged into the root catalog entry by the scanning, folder, remote and disc flows.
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
The desktop and CLI hosts namespace collections by plugin ID. The collections survive restarts and are available
without an open catalog. Use `CreateTemporaryCollection(name)` for operation-local records. Each call creates
an independent collection that is deleted when its handle is disposed.

Use `ICatalogCollection` and live-source folder registration for records that belong to a catalog. Live writes use the `ILiveSourceWriter` supplied when the host registers the source folder. The writer
handles insertion, updates and deletion until the registration ends. Query-based property updates and
item `SaveAsync` calls use the catalog service directly.

## Embedded Options configuration (SDK 2.0 migration, #828)

`IPluginConfigurationCapability.CreatePageAsync(request, cancellationToken)` replaces the former
modal `ConfigureAsync` contract. Recompile configuration plugins against SDK 2.0; remove their
configuration Windows and the descriptor's Width/Height arguments. Other capabilities are unchanged.

SDK 3.0 (#1340) makes this the only Options mechanism: plugins contribute one or more pages through
`Configurations`, operational surfaces such as the catalog contacts manager or the AI provider settings
are configuration pages too, and `IOptionsPageCapability` no longer exists.

- `PluginConfigurationDescriptor(ConfigurationId, Title, Group, Order)` identifies one page. Keep the ID
  stable; the host uses plugin ID plus configuration ID, not the possibly duplicated/translated title.
  `Group` is optional: pages sharing a group are nested under one parent in the Options sidebar, while
  pages without a group stay top-level. `Order` sorts plugin pages; lower values come first.
- Return a fresh `PluginConfigurationPage` for each Options session. Its `createContent` callback must
  return an embeddable Avalonia `Control`, never a `Window`. The framework-neutral `object` boundary
  keeps Avalonia out of the abstractions/runtime assemblies. Content is created lazily on the UI thread.
- Load `request.CurrentSettings` into a private editor. The page and control are retained when navigating,
  searching, or disabling/re-enabling the plugin within the same dialog.
- The page's `AcceptAsync` callback validates and returns a snapshot in `PluginConfigurationResult`.
  It may run repeatedly after a failed Save. Plugin-side work belongs here, not in `CreatePageAsync`:
  a page that manages host state accepts by performing that work and returning `request.CurrentSettings`
  unchanged, while a settings page must not persist settings or change consumers itself.
  A validation failure stays inline on that page and prevents Options from closing.
- A draft that cannot be created or embedded is reported inline on its page but contributes no settings,
  so it does not block saving built-in or other plugin settings. Its category remains available for review.
- The host validates all visited, enabled pages before committing through `PluginConfigurationStore`,
  then applies settings to `IPluginSettingsConsumer` instances. Unvisited or disabled pages are not saved.
  Cancel/close disposes drafts without accepting them; supply a disposal callback for owned resources.
- Creation and acceptance must honor cancellation and return promptly. Asynchronous timeouts appear inline;
  the host disposes late-created pages. Synchronous UI callbacks must not block: in-process plugins cannot
  be forcibly terminated. A failed or timed-out load is retried when the page is selected again, without
  retrying on a timer.
- CLI/headless hosts use `PluginConfigurationStore.GetSettings` / `SaveSettings` without creating a page.
  They may also create/accept a page without accessing `Content` to normalize a settings dictionary.
  `PluginConfigurationManager.SaveSettings` additionally refreshes currently loaded consumers.

See the [Sample Configuration source](https://github.com/SkyCD/SkyCD.Plugin.Sample.Config/tree/main/src/SkyCD.Plugin.Sample.Config/Configuration) for the editor, lazy control and acceptance callbacks. The four production
examples are Audio, EBook, EComic and Fonts. Discovery remains assembly/capability based.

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
Call `OpenOptionsPageAsync` with a `PluginConfigurationDescriptor.ConfigurationId` from that plugin's
`IPluginConfigurationCapability.Configurations`. The desktop host selects that page in Options and
the task completes when Options closes. If the page or desktop UI is unavailable, the task completes
without opening a dialog.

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
  `FindById`, `FindByIdAsync` and `GetAll`. Use `ExecuteUpdateAsync` to modify existing item
  properties, `ReplaceAsync` to populate owned catalogs and `ILiveSourceWriter` for live-source records.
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
  `IPluginIconResolver`, `IHttpClient`, `INetworkAvailability`, and `IPluginDatabaseService`.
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

The working Couchbase Lite database stores committed item, catalog property, tag definition and virtual collection changes in the
`catalog_action_log` collection. Each record identifies its catalog collection and item ID, UTC timestamp,
actor kind and ID, operation, and previous and resulting stored JSON values. Plugin service writes use
the registered plugin ID. Host writes use the operating-system user name. The log shares the transaction
with the corresponding catalog change, so failed and rolled-back operations leave no history entries.
The collection is independent of working catalog collections and survives closing or replacing a catalog.
