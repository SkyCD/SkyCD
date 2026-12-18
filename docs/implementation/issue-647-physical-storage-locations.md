# Issue #647: Physical storage location management

Physical storage locations are owned by the Locations plugin
(`SkyCD.Plugin.Feature.Locations`, issue #3196). The host keeps no location model,
service, picker, metadata section or specialized collection handling.

## Storage

- Location definitions are stored in the plugin-owned `location-definitions`
  collection, scoped by catalog identifier. A stable definition ID is used so
  renaming edits the name only and assignments referenced by ID never orphan.
- Assignments live on each entry as a typed `ItemLocation` under the
  `skycd.item_location` catalog property. The Locations plugin registers the
  property model through `ICCatalogPropertyModelProvider`; the host hydrates and
  stores the value generically. A stored location is a snapshot of the
  definition's name and geographic details plus its `SourceId`. Assignments
  travel with the entry and disappear when it is deleted.
- Existing databases that still hold the former host `locations` collection are
  read through the generic `ICatalogService.OpenCatalogCollection` contract and
  migrated into the plugin-owned definitions store. Portable catalogs retain
  definitions in the `locationDefinitions` metadata section.

## Importing locations

File-format plugins write source locations under `skycd.item_location` as a raw
property graph. When the Locations plugin is enabled, its import capability
resolves the source ID from definitions or finds or creates a destination
location from the supplied name and geographic details. The raw value is retained
for subsequent reads and exports even when the plugin is disabled.

## Resolution

A location assigned to a media/volume entry is inherited by its descendants; any
entry may carry its own override. Effective location resolution walks the parent
chain to the nearest assignment. The plugin manages create/rename/delete and
provides the details column, advanced search field, entry commands and picker UI.

## In-use reporting

Delete confirmation counts entries whose effective location (own or inherited) is
the given location. Entries referencing a retained definition stay associated
with it.

## Export limitations

- WinCatalog CSV and XML are read-only (`CanWrite: false` / no export); locations
  assigned in SkyCD are never written back to those reports.
- ZDC export writes the retained `L.DS` value back unchanged, so the disc storage
  location round-trips losslessly; a blank `DS` present in the source is reported
  on import and omitted on save.

## Tests

The standalone WinCatalog, NativeSkyCD and CDCatalogExpert repositories cover
blank-value reporting and raw value preservation on import. The Locations plugin
repository covers model registration, assignment, clearing, inheritance, legacy
collection migration and portable round trips.
