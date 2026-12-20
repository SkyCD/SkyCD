# Plugin SDK Versioning and Compatibility Policy

## Scope
Applies to the `SkyCD.SDK` package (assembly `SkyCD.SDK`, source repository [SkyCD/SkyCD.SDK](https://github.com/SkyCD/SkyCD.SDK), namespaces
`SkyCD.SDK.*`) and runtime discovery behavior.

## Semantic Versioning Rules
- SDK uses SemVer: `MAJOR.MINOR.PATCH`. Initial packages use `3.0.0-alpha.1`,
  `3.0.0-alpha.2`, and successive alpha numbers before the stable `3.0.0` release.
- `PATCH`: documentation or non-breaking implementation detail changes.
- `MINOR`: backward-compatible additions (new optional members, new capability interfaces).
- `MAJOR`: breaking contract changes (removed/renamed members, changed signatures, behaviorally incompatible changes).

## Host Compatibility
- Every plugin must declare:
  - `IPlugin.Version`
  - `IPlugin.MinHostVersion`
- Runtime compatibility check:
  - plugin is loadable only if `HostVersion >= MinHostVersion`

## Breaking Change Process
1. Propose change in a dedicated issue/PR with impact table.
2. Bump SDK major version.
3. Provide migration notes and sample updates.
4. Keep previous major branch support window documented.

## SDK 3.0 namespace migration (#1114)

The contract namespaces were renamed from `SkyCD.Plugin.Abstractions.*` to `SkyCD.SDK.*`, so the SDK now
has a single identity: assembly `SkyCD.SDK`, package id `SkyCD.SDK` and namespace root `SkyCD.SDK`. This
is a binary- and source-breaking change for plugins compiled against the old namespace. It lands inside the
unreleased `3.0.0` major, so no additional major bump is required and no transition shim is shipped.

| Previous contract | SDK 3.0 replacement |
|---|---|
| `namespace SkyCD.Plugin.Abstractions.*` | `namespace SkyCD.SDK.*` |
| `using SkyCD.Plugin.Abstractions.Capabilities;` | `using SkyCD.SDK.Capabilities;` |
| `[assembly: SkyCD.Plugin.Abstractions.Lifecycle.PluginId("...")]` | `[assembly: SkyCD.SDK.Attributes.PluginId("...")]` |
| `clr-namespace:SkyCD.Plugin.Abstractions.Capabilities.Media;assembly=SkyCD.SDK` | `clr-namespace:SkyCD.SDK.Capabilities.Media;assembly=SkyCD.SDK` |
| `SkyCD.SDK.Capabilities.Capture.*` (`ICaptureSourcePluginCapability`, `ICaptureSourceHostApi`, `CaptureSourceKind`, `CaptureDevice`, `CapturePreviewResult`, `CapturedCatalogFile`, …) | `SkyCD.SDK.Capabilities.Sources.*` (`ISourceFactoryPluginCapability`, `ISourceFactoryHostApi`, `SourceKind`, `SourceDevice`, `SourcePreviewResult`, `SourceFile`, …) |
| `SkyCD.SDK.Capabilities.Media.IAudioCdMetadataCapability` / `AudioCdDiscRequest` / `AudioCdCapture` / `AudioCdProviderCapture` / `IAudioCdMetadataProvider` and `SkyCD.SDK.Capabilities.Volume.*` (`IVolumeMetadataCapability`, `VolumeMediaContext`, `VolumeDescriptor`, `VolumeExtractionResult`, `IVolumeMetadataProvider`) | `SkyCD.SDK.Capabilities.Media.IMetadataGatherer` / `MediaTarget` / `MetadataGatheringInput.IndexQueue` for contributed items; the host seam `IMediaTargetMetadataProvider` / `MediaTargetProviderCapture` is host-internal (#1355); `Capabilities.Volume` is deleted |
| `SkyCD.SDK.PluginFailure` | `SkyCD.SDK.Plugins.PluginFailure` |
| `SkyCD.SDK.Capabilities.Catalog.ToolbarContribution` / `ToolbarButtonContribution` | `SkyCD.SDK.Capabilities.Toolbars.*` |
| `SkyCD.SDK.Capabilities.Catalog.ILocationApi` (and the location exceptions, `CatalogLocationInfo`) | `SkyCD.SDK.Capabilities.Catalog.Locations.*` |

Only type and namespace names changed. `PluginId`, `FormatId`, attribute values, existing
`[assembly: PluginId(...)]` strings and persisted plugin state keep their exact values. External authors
update the `using` directives, rebuild against `SkyCD.SDK` 3.0 and reinstall the plugin.

### Media target contract (#1338)

`MediaTarget` describes any catalog medium instead of only a drive: `Kind` is one of `Volume`,
`OpticalDisc`, `Folder`, `File`, `NetworkFolder`, `NetworkResource` or `SourceFolder` (a plugin-filled
source folder with no address of its own). `Location` carries the path, UNC path or URL and is `null`
for `SourceFolder`; `Name` is the catalog entry name; `Facts` exposes the entry properties the host
already captured (`VolumeLabel`, `DriveType`, `URL`, ...) under their catalog keys. A gatherer
receives it as `MetadataGatheringInput.MediaRoot`, returns `true` from `IsSupported` for each kind
it serves and reads `Kind` and `Location` in `GatherAsync`; results are merged into the media,
folder, remote and disc roots alike.

### Unified metadata gatherer (#2736)

All metadata plugins implement `IMetadataGatherer`. The separate file, media-root, online and
description capability contracts were retired and their host paths now run through the same
gatherer pipeline.

| Retired contract | SDK 3.0 replacement |
|---|---|
| `IMediaMetadataCapability`, `ILocalMediaMetadataCapability` | `IMetadataGatherer` with file input (`MetadataGatheringInput` `FileName`, `Path`, `Stream`, `OpenFileStream`) |
| `IMediaPreviewCapability`, `ILocalMediaPreviewCapability` | `IMetadataGatherer` publishing preview images into the standard catalog properties |
| `IMediaTargetMetadataCapability` (`Supports`, `CaptureAsync`) | `IMetadataGatherer` over `MetadataGatheringInput.MediaRoot` (`IsSupported`, `GatherAsync`) |
| `IOnlineMetadataSourceCapability` | `IMetadataGatherer` with `MetadataTarget` kind `Url` or `Text`, `SourceId`, `KnownHosts` and `IsOptIn` |
| `IDescriptionGeneratorCapability` | `IMetadataGatherer` writing `KnownPropertyKeys.Description`; metadata suggestions stay on `IProvidesMetadataSuggestions` |

Gatherers declare priority through `GatheringPriority` or the `SkyCD.Metadata.Priority` assembly
metadata override, and opt into explicit-only work through `IsOptIn`. Archive and container plugins
still contribute entries through `IIndexWorkItemProvider`; the host passes the index source through
`MetadataGatheringInput.IndexSource` and queues contributed items through `IndexQueue`.

## SDK 3.0 Options unification (#1340)

Tools > Options now lists every plugin page through `IPluginConfigurationCapability` only. Plugins may
contribute several configuration pages, the descriptor gained `Order`, and the page's accept callback is
the place for plugin-side work (managing host state) as well as settings validation. AI provider and ACP
agent management moved out of the host into the plugins that own them.

| Previous contract | SDK 3.0 replacement |
|---|---|
| `IOptionsPageCapability` / `OptionsPageDescriptor` | `IPluginConfigurationCapability.Configurations` with `PluginConfigurationDescriptor.Order` |
| `IPluginConfigurationCapability.Configuration` (one page) | `IReadOnlyList<PluginConfigurationDescriptor> Configurations` |
| Host-owned AI provider settings page (`IAiProviderSettingsCapability`) | Configuration page contributed by `SkyCD.Plugin.Ai.Provider`; settings stay plugin-owned |
| Host-owned ACP agent settings page (`IAcpAgentSettingsCapability`) | Configuration page contributed by `SkyCD.Plugin.Ai.Description`; settings stay plugin-owned |
| `AcpAgentChoice` / `AcpAgentSettings` in `SkyCD.SDK.Capabilities.Media` | Plugin-internal records in `SkyCD.Plugin.Ai.Description` |

Persisted plugin settings, configuration IDs and plugin IDs keep their values.

### Configuration navigation (#2772)

SDK 3.0.0-alpha.68 replaced `IOptionsNavigationConsumer` with `IUserConfigurationService`.
SDK 3.0.0-alpha.100 consolidates configuration navigation and status-bar operations in
`SkyCD.SDK.Services.IUserInterfaceService`. Update capability constructors to request the unified service
and call `OpenOptionsPageAsync(configurationId, cancellationToken)`. Continue to declare and build contributed pages
through `IPluginConfigurationCapability`.

## SDK 3.0 removal of the clipboard and file-dialog host services (#1339)

## SDK 2.0 / SkyCD v3 configuration migration (#828)

The SDK major version is now `2.0.0` (previously the implicit `1.0.0`). Configuration is a breaking
contract change, not a modal compatibility shim. Existing settings dictionaries and plugin IDs remain
unchanged. Rebuild external configuration plugins; this development branch does not provide an SDK 1
configuration adapter. Previously released binaries/branches are not modified by this migration.

| Previous contract | SDK 2.0 replacement |
|---|---|
| `IPluginConfigurationCapability.ConfigureAsync` | `CreatePageAsync` returns an isolated `PluginConfigurationPage` |
| Descriptor `Width` / `Height` | Host-owned Options layout; descriptor keeps ID and title |
| Plugin-owned configuration Window / OK / Cancel | Embedded control plus side-effect-free acceptance callback |
| Immediate persistence after modal OK | Host batch persistence on Options Save, disposal on Cancel/close |

The four production configuration plugins and [Sample Configuration](https://github.com/SkyCD/SkyCD.Plugin.Sample.Config) demonstrate
the new contract. See [SDK contracts](sdk-contracts.md#embedded-options-configuration-sdk-20-migration-828) for
threading, draft ownership, cancellation and headless use. Other capability signatures are unchanged.

## SDK 3.0 typed plugin storage and settings (alpha.103)

Plugin-defined models implement `IModel<TId>` and all backed collections implement `IQueryableCollection<T, TId>`.
Collections have typed identifiers and a `Changed` event that reports successfully committed changes.

| Previous contract | SDK 3.0.0-alpha.103 replacement |
|---|---|
| `IPluginDatabaseService.OpenCollection(name)` | `GetCollection<TRecord, TId>(name)` |
| `CreateTemporaryCollection(name)` | `CreateTemporaryCollection<TRecord, TId>(name)` returning `IPluginTemporaryCollection<TRecord, TId>` |
| `PluginDocumentRecord` | Plugin-defined `IModel<TId>` |
| Shared settings dictionary record | `GetSettingsCollection<TSettings, TId>()` |
| `IPluginConfigurationCapability.Configurations` and configuration request/result/page | `ConfigurationPages` dictionary of `IPluginConfigurationPage` objects whose instances implement validation, commit and abort |
| `IPluginSettingsConsumer` | Subscribe to `IPluginSettingsCollection<TSettings, TId>.Changed` |
| `IUserInterfaceService.OpenOptionsPageAsync` | `AvailableConfigurationPages` and `IPluginConfigurationPage.OpenAsync` |
| `ILiveSource.GetFormFieldsForCreateAsync` | `CreateConfigurationAreaAsync` with an `ILiveSourceConfigurationArea` returning a typed `Configuration` |

Existing stored values remain readable through case-tolerant model deserialization. Plugin IDs, configuration IDs and
persisted storage keys remain stable.

## SDK 3.0 MIME type collection (alpha.108)

| Previous contract | SDK 3.0.0-alpha.108 replacement |
|---|---|
| `IMimeTypeRegistry` | `IMimeTypeCollection` in capability constructors |
| `IMimeTypeRegistryConsumer.InitializeMimeTypeRegistry` | Constructor injection |
| `MimeTypeRegistration` | `MimeTypeMapping` with `MimeType` as its `Id` and `ReadOnlyCollection<string> Extensions` |

The read-only collection supports LINQ queries, identifier lookup, dictionary snapshots through `AsDictionary()`, and change notifications for the effective host mappings.

## Capability Evolution
- Additive capability changes should prefer new interfaces (e.g. `IMenuPluginCapabilityV2`) to avoid breaking existing plugins.
- Host should probe capabilities dynamically at runtime.

## Runtime Discovery Contract
- Runtime discovers plugin classes implementing `IPlugin`.
- Runtime discovers capabilities by implemented interfaces inheriting `IPluginCapability`.
- Incompatible plugins are skipped, not crashed.

## SDK 3.0.0-alpha.80 catalog description fields (#3029)

Use `IMetadataGatherer` for descriptions and write `KnownPropertyKeys.Description` to the
gatherer dictionary. Cached thumbnails use the standard metadata key, and audio is read from the source stream.
The SDK's earlier description generator, plan and host API contracts have been removed.

## SDK 3.0 description generator unification (#1341)

Generated descriptions and the Options implementation identity now share one capability. Replace
`IGeneratedDescriptionCapability` with `IDescriptionGeneratorCapability` and remove the separate
`IAiDescriptionImplementationCapability`; the host persists `ImplementationId` for every generator.

| Previous contract | SDK 3.0 replacement |
|---|---|
| `IGeneratedDescriptionCapability` | `IDescriptionGeneratorCapability` (adds `ImplementationId`, `ImplementationName`) |
| `IAiDescriptionImplementationCapability` | Removed; identity lives on `IDescriptionGeneratorCapability` |
| `AiDescriptionImplementationIds` (SDK) | Removed; each plugin owns its own stable id |

`IDescriptionGeneratorCapability`, `DescriptionGenerationPlan` and `IDescriptionGenerationPlanner`
were removed again in SDK 3.0.0-alpha.80 (#3029); descriptions now use `IMetadataGatherer` and
`KnownPropertyKeys.Description`.

## SDK 3.0 description entry facts (#1342)

The `Capabilities.GenDesc` area named a single shipped plugin inside the SDK. The helper is generic to any
description generator, so it moved next to the generator contracts in `Capabilities.Media`.

| Previous contract | SDK 3.0 replacement |
|---|---|
| `GenDescEntryContext` | `DescriptionEntryFacts` |
| `IGenDescHostApi.GetEntryContextAsync` | `IDescriptionEntryFactsApi.GetEntryFactsAsync` |
| `IGenDescHostConsumer.InitializeGenDescHost` | `IDescriptionEntryFactsConsumer.InitializeDescriptionEntryFacts` |

## SDK 3.0 description entry facts removal (#2771)

Template variables now come from the selected entry's stored media properties, which any
plugin reads through constructor-injected `ICatalogCollection` (#2750). No host callback and no
description-specific facts contract remain: GenDesc binds the stored property keys directly,
so the host neither synthesizes aliases nor merges a separate metadata cache.

| Previous contract | SDK 3.0 replacement |
|---|---|
| `IDescriptionEntryFactsApi.GetEntryFactsAsync` | Removed; read `CatalogItem.Properties` from `ICatalog.Items.GetAll` |
| `IDescriptionEntryFactsConsumer.InitializeDescriptionEntryFacts` | Removed; take `ICatalogCollection` as an optional constructor parameter |
| `DescriptionEntryFacts` | Removed; plugins own their entry read model |

The host stops implementing and injecting the callback. Delete the three types from
`SkyCD.SDK.Capabilities.Media` in the SDK repository once no published plugin references
them; until then they resolve but nothing in the host satisfies them.

## SDK 3.0 host-internal contract trim (#1355)

Two areas named host seams in the authoring package. Plugins never implemented or called either, so they
moved next to the host code that owns them.

| Previous contract | SDK 3.0 replacement |
|---|---|
| `SkyCD.SDK.Capabilities.Media.IMediaTargetMetadataProvider` / `MediaTargetProviderCapture` | `SkyCD.Plugin.Host.Media.*`; plugins implement `IMetadataGatherer` and receive `MediaTarget` as `MetadataGatheringInput.MediaRoot` |
| `SkyCD.SDK.Localization.ILocalizationService` / `LanguagePack` | `SkyCD.UI.Localization.*`; plugins keep constructor-injected `ITranslationService` |

## SDK 3.0 item action contract removal (#1358)

`IActionProvider` shipped launch/install actions per item, but no host surface ever resolved the contract,
so a plugin could publish actions the catalog never showed. Per-item host commands come only from
`IMenuPluginCapability.ContextMenuContributions` (`MenuContribution`).

| Previous contract | SDK 3.0 replacement |
|---|---|
| `SkyCD.SDK.Capabilities.Actions.IActionProvider` | Removed; contribute item commands through `IMenuPluginCapability.ContextMenuContributions` |
| `SkyCD.SDK.Capabilities.Actions.SkyAction` | Removed; use `MenuContribution` with the plugin's own handler |
| `SkyCD.SDK.Capabilities.Actions.Item` | Removed; entry commands receive host `CatalogItem` values |

## SDK 3.0 alpha.75 configured AI services (#2989)

The SDK replaces the earlier text and multimodal generation contracts with
`IArtifactIntelligentServicesProvider` and `IArtificialIntelligenceService`. The host injects the provider into consumer constructors.
The host qualifies service IDs with their owning plugin IDs. Providers return plain text
and can accept explicit binary attachments through `AskAsync`. Description, translation,
and filtering prompts live in their respective consumers.
AI request failures use specific exception types derived from `AiGenerationException`.

## SDK 3.0 alpha.95 catalog collection (#223)

`ICatalogCollection` replaces `ICatalogService`. Both `ICatalogCollection` and `ICatalogItemsCollection`
derive from `ICatalogQueryableCollection<T>`, which extends `IQueryable<T>` and `ICollection<T>` and
provides the string indexer, `FindById`, `FindByIdAsync` and `GetAll`; `ICatalogItemsCollection`
keeps item mutation methods.

| Previous contract | SDK 3.0 replacement |
|---|---|
| `ICatalogService.GetCatalog()` | `ICatalogCollection.Active` |
| `ICatalogService.GetCatalog(catalogId)` | `ICatalogCollection.FindById(catalogId)` or `catalogs[catalogId]` |
| `ICatalogService.CreateTemporaryCatalog()` | `ICatalogCollection.CreateTemporary()` |
| `ICatalogService.SelectItemAsync(id, cancellationToken)` | `ICatalogCollection.SelectItemAsync(id, cancellationToken)` |
| `SkyCD.SDK.Services.ICatalogService` | Removed; inject `ICatalogCollection` |

## SDK 3.0 alpha.95 catalog object save (#223)

`ICatalog` and `CatalogItem` implement `ICatalogObject`, which exposes `Id`, `Properties` and
`SaveAsync`. Mutate `CatalogItem.Properties` on an item from a writable host catalog and call
`SaveAsync()` to persist changed item properties; writer, assessment and reader items remain
read-only and reject `SaveAsync()` with `NotSupportedException`. Catalog saving is unchanged.
`ICatalog.FileName` exposes the backing catalog file name without its directory, or null when the
catalog has no backing file. New, temporary and independent catalogs return null; file-format read,
assessment and write catalogs expose the target file name. `ICatalog.FileFormatId` exposes the ID of
the file format that will be used to save the catalog, or null when no format is known. The
displayed catalog reports the active format after it is opened or saved; temporary, independent and
unknown-format snapshot catalogs return null, while file-format readers report the reader format and
save assessment and write catalogs report the resolved save format. `ICatalog.HasUnsavedChanges`
reports whether the displayed catalog has edits that have not been saved to its backing file;
temporary, independent and file-format snapshot catalogs return false.

When saving a catalog whose active format is no longer provided by an installed plugin, the host
shows an error asking whether to choose a new file format. Confirming opens the Save As picker;
cancelling leaves the file and catalog unchanged.

## SDK 3.0 alpha.95 catalog auxiliary data provider removal (#223)

`ICatalogAuxiliaryDataProvider` and `CatalogAuxiliaryDataGroup` are removed. Feature plugins store
catalog-scope data in `ICatalog.Properties` or item properties with registered property models, and
`IFileWriter.AssessDataLossAsync` reports values the selected output format cannot preserve.

| Previous contract | SDK 3.0 replacement |
|---|---|
| `ICatalogAuxiliaryDataProvider.GetAuxiliaryData()` | Catalog or item properties assessed by `IFileWriter.AssessDataLossAsync` |
| `CatalogAuxiliaryDataGroup` | Removed; `FileFormatDataLossItem` returned by `IFileWriter.AssessDataLossAsync` |

## SDK 3.0 alpha.95 import hook removal (#223)

`ICatalogImportPluginCapability` and `ImportOutcome` are removed. Core converts imported property values
through the models registered with `ICatalogPropertyModelProvider`, so plugins no longer implement a
post-import hook.

| Previous contract | SDK 3.0 replacement |
|---|---|
| `SkyCD.SDK.Capabilities.Catalog.ICatalogImportPluginCapability` | Removed; register property models through `ICatalogPropertyModelProvider` |
| `SkyCD.SDK.Capabilities.Catalog.ImportOutcome` | Removed |
