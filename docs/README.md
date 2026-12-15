# SkyCD documentation

## Contributing to the host

- [Repository map and contributor rules](../AGENTS.md#project-structure-skycd)
- [Build and optional Marketplace conformance tests](../README.md#development)
- [Localization keys and catalogs](localization.md)
- [Dependency and license policy](legal/dependency-policy.md)
- [Visual accessibility checks](testing/visual-accessibility-qa.md)

## Host architecture and operations

- [Local persistence](../README.md#local-persistence)
- [Catalog scan traversal](architecture/catalog-scan-traversal.md)
- [Catalog undo and redo](architecture/catalog-undo-redo.md)
- [Background media sync](background-media-sync.md)
- [Plugin discovery and runtime loading](plugins/runtime-loading.md)
- [Marketplace catalog and installation](plugins/marketplace-catalog.md)

## Plugin authoring

- [Published SDK and authoring examples](https://github.com/SkyCD/SkyCD.SDK)
- [SDK contracts](plugins/sdk-contracts.md)
- [Plugin project layout](plugins/plugin-project-layout.md) and [assembly naming](plugins/assembly-naming.md)
- [Shared build and release workflows](plugins/shared-release-workflow.md)

## Format reference

- [Native ASCD and legacy SkyCD formats](plugins/legacy-skycd.md)
- [File-format and export plugin reference](plugins/README.md)

## Historical material

- [Original v3 migration blueprint](architecture/v3-migration.md)
- [Migration plans and parity trackers](migration/)
- [Issue-specific implementation notes](implementation/). For current contributor requirements, follow the guides linked from [AGENTS.md](../AGENTS.md).
