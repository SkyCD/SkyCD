# Issue #647: Physical storage location management

## Storage

- `LocationDocument` (`locations` collection): stable `Id` (`loc-<slug>`, suffixed
  `-2`, `-3`, ... on collision) and `Name`. Renaming edits the name only, so
  assignments referenced by id never orphan.
- Assignments live on each entry as a typed `ItemLocation` under
  `KnownPropertyKeys.ItemLocation` (`skycd.item_location`). Its `SourceId` references the
  catalog's location definition. Assignments travel with the entry and disappear when it is deleted.
- `CatalogDocument.Location` is a projected display name only; it is never persisted.

## Importing locations

File-format plugins expose source locations using the SDK's typed `ItemLocation` property.
`CatalogLocationService.BindImportedLocation` resolves a source ID from catalog location
definitions or finds or creates a destination location from the supplied name and geographic
details. The catalog retains the typed location for subsequent reads and exports.

## Resolution (`CatalogLocationService`)

A location assigned to a media/volume entry is inherited by its descendants; any
entry may carry its own override. Effective location resolution walks the parent
chain to the nearest assignment. Create/rename/merge/delete manage the location
documents; merge rewrites assignments to the target and delete sweeps assignments
from every entry, so no orphan references remain.

## In-use reporting

`CountUsages` counts entries whose effective location (own or inherited) is the
given location; `CountDirectUsages` counts direct assignments only. Both back the
confirmations shown before rename, merge, and delete.

## Export limitations

- WinCatalog CSV and XML are read-only (`CanWrite: false` / no export); locations
  assigned in SkyCD are never written back to those reports.
- ZDC export writes the retained `ZdcStorageLocation` back to `L.DS` unchanged, so
  the disc storage location round-trips losslessly; a blank `DS` present in the
  source is reported on import and omitted on save.

## Tests

`tests/SkyCD.Plugin.WinCatalog.Csv.Tests`, `tests/SkyCD.Plugin.WinCatalog.Xml.Tests`,
and `tests/SkyCD.Plugin.CdCatalogExpert.Tests` cover blank-value reporting and raw
value preservation on import; `tests/SkyCD.App.Tests` covers the location model
(persistence, inheritance, override, in-use reporting) against real Couchbase Lite
databases.
