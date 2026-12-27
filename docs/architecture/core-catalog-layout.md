# Catalog code in SkyCD.Core

Paths in this guide are relative to [src/SkyCD.Core](../../src/SkyCD.Core).

| Task | Start here |
| --- | --- |
| Open, import, or convert a catalog file | [Catalog/FileFormats](../../src/SkyCD.App/Core/Catalog/FileFormats) contains `CatalogLoadService`, `CatalogImport`, and `CatalogConversion`. |
| Prepare a catalog for save or export | [Catalog/Writing](../../src/SkyCD.App/Core/Catalog/Writing) contains `CatalogWritePreparation`, `CatalogSaveSnapshot`, and the item and property projections. |
| Load or store catalog documents and status variants in the database | [Catalog/Persistence](../../src/SkyCD.App/Core/Catalog/Persistence) contains the repositories and their [document models](../../src/SkyCD.App/Core/Catalog/Persistence/Documents). |
| Find the collections for an open catalog | [Catalog/Scope](../../src/SkyCD.App/Core/Catalog/Scope) contains collection naming, leases, and scope data access. |
| Resolve or invoke a file-format plugin | [Plugins/Runtime/FileFormats](../../src/SkyCD.App/Core/Plugins/Runtime/FileFormats) contains `FileFormatManager`, handler dispatch, and file-format errors. Plugin-facing contracts live in `SkyCD.SDK`. |

`CatalogLoadService` reads through `FileFormatManager` and passes the decoded payload to its caller’s import callback. `CatalogImport` handles importing records into the catalog database. For reader or writer selection, start at `FileFormatManager`. For incorrect data in a save or export, start with the snapshot and projections under `Catalog/Writing`. The desktop app calls those helpers from [CatalogSaveService](../../src/SkyCD.App/Presentation/Catalog/Persistence/CatalogSaveService.cs), and the CLI conversion command uses them through `CatalogConversion`.

Namespaces for these services match their folders under `SkyCD.Core`. Catalog persistence documents retain their `SkyCD.Documents` type names because stored action logs can contain assembly-qualified model names. Their source lives alongside the repositories that use them.
