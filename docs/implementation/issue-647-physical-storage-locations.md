# Issue #647: Physical storage location management

Physical storage locations are owned by the Locations plugin
(`SkyCD.Plugin.Feature.Locations`, issue #3196). The host keeps no location model,
service, picker, metadata section or specialized collection handling.

## Storage

- Locations are item-level snapshots. Each assignment lives on an entry as a
  typed `ItemLocation` under the `skycd.item_location` catalog property. The
  Locations plugin registers the property model through
  `ICatalogPropertyModelProvider`; the host hydrates and stores the value
  generically. A stored location carries its `SourceId`, name and geographic
  details, travels with the entry and disappears when it is deleted.
- Reusable location presets are plugin-owned app options in the
  `location-presets` collection. Assigning a preset copies a full snapshot onto
  each selected entry, so later preset edits or renames do not change existing
  assignments.

## Importing locations

File-format plugins write source locations under `skycd.item_location` as a raw
property graph that already includes the location snapshot. When the Locations
plugin is enabled, it offers those item snapshots as picker choices and resolves
their names directly. The raw value is retained for subsequent reads and exports
even when the plugin is disabled. No catalog-level location metadata is imported
or exported.

## Resolution

A location assigned to a media/volume entry is inherited by its descendants; any
entry may carry its own override. Effective location resolution walks the parent
chain to the nearest item-level assignment. The plugin manages preset
create/rename/delete and provides the details column, advanced search field, entry
commands and picker UI.

## Export limitations

- WinCatalog CSV and XML are read-only (`CanWrite: false` / no export); locations
  assigned in SkyCD are never written back to those reports.
- ZDC export writes the retained `L.DS` value back unchanged, so the disc storage
  location round-trips losslessly; a blank `DS` present in the source is reported
  on import and omitted on save.

## Tests

The standalone WinCatalog, NativeSkyCD and CDCatalogExpert repositories cover
blank-value reporting and raw value preservation on import. The Locations plugin
repository covers model registration, item snapshot assignment and clearing,
preset handling, inheritance and snapshot choice scoping.
