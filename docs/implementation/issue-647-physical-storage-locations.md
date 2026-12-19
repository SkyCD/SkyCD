# Issue #647: Physical storage location management

Physical storage locations are owned by the Locations plugin
(`SkyCD.Plugin.Feature.Locations`, issue #3196). The host keeps no location model,
service, picker, metadata section or specialized collection handling.

## Storage

- Catalog-scoped location definitions live in the `locationDefinitions` catalog
  property. The Locations plugin registers the typed `LocationDefinitions` model
  through `ICatalogPropertyModelProvider`; the host preserves catalog properties
  generically on save, open, import, export and catalog conversion. Each
  definition carries a stable id, name and optional geographic details.
- Item assignments are scalar references in the `LocationId` item property. The
  Locations plugin registers the typed `LocationReference` model, which
  serializes as the referenced definition id. Assigning a location updates or
  adds the catalog definition and sets the item reference; clearing removes the
  reference. The reference travels with the entry and disappears when it is
  deleted.
- Legacy item snapshots stored as `skycd.item_location` remain readable and are
  preserved unchanged for older catalogs and external format imports. The
  Locations plugin registers the `ItemLocation` model for those snapshots, but
  new ASCD catalogs use the catalog definition plus item reference shape.
- Reusable location presets are plugin-owned app options in the
  `location-presets` collection. Assigning a preset copies it into the catalog
  definitions and references that definition from each selected entry, so later
  preset edits or renames do not change existing assignments.

## Importing locations

File-format plugins preserve catalog-level `locationDefinitions` and item-level
`LocationId` values through the SDK's generic catalog and item property
collections. NativeSkyCD writes ASCD catalogs in their catalog-metadata plus
item-reference shape: location definitions in the catalog metadata line and
scalar `LocationId` references on item rows. It does not require any old
location-specific host or SDK contract.

External format plugins that still import item snapshots write them under
`skycd.item_location`; the Locations plugin interprets those snapshots when
enabled and they are retained for subsequent reads and exports even when the
plugin is disabled.

## Resolution

A location reference on a media/volume entry is inherited by its descendants;
any entry may carry its own override. Effective location resolution walks the
parent chain to the nearest item-level assignment. A scalar reference resolves
against the catalog `locationDefinitions` entry and takes precedence over a
legacy snapshot on the same item; a snapshot is used when no matching catalog
definition is available. The plugin manages preset create/rename/delete and
provides the details column, advanced search field, entry commands and picker
UI.

## Export limitations

- WinCatalog CSV and XML are read-only (`CanWrite: false` / no export); locations
  assigned in SkyCD are never written back to those reports.
- ZDC export writes the retained `L.DS` value back unchanged, so the disc storage
  location round-trips losslessly; a blank `DS` present in the source is reported
  on import and omitted on save.

## Tests

The standalone WinCatalog, NativeSkyCD and CDCatalogExpert repositories cover
blank-value reporting and raw value preservation on import. The NativeSkyCD
repository also covers ASCD catalog definition and item reference round trips.
The Locations plugin repository covers model registration, catalog definition
and item reference assignment and clearing, preset handling, inheritance,
legacy snapshot compatibility and snapshot choice scoping.
