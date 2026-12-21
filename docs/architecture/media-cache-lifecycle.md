# Catalog metadata and preview persistence

The host invokes SDK `IMetadataGathererCapability` implementations through `MetadataPipeline`. Gatherers receive a
property snapshot and write typed fields into it. The pipeline merges successful writes into its
destination collection. Plugins own any caching they require. Built-in host MIME stages
(`ConfigFileMimeTypeGatherer` and `ExtensionMimeTypeGatherer`) are gatherers in the same queue at the
highest priorities, so `MimeType` is resolved before plugin gatherers run.

Scan and capture destinations stage the gathered properties until publication. Couchbase transactions
publish the resulting `CatalogDocument` objects. For captured files, the transaction saves the
properties and removes the pending queue item together. Online lookups use the same gatherers and
persist their output on the catalog document.

Search, details, and export read catalog properties regardless of how they were filled. The preview
pane and browser thumbnails display images supplied by gatherers in the standard thumbnail and cover
image properties. The preview component's bounded cache holds decoded images in memory only.
