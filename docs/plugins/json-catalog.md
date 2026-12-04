# SkyCD JSON Catalog (`skycd-json`)

SkyCD writes this schema through the JSON export. Existing SkyCD JSON catalogs can be read by
explicitly selecting `skycd-json` in the CLI. Use ASCD for regular catalog saves.

## Envelope

```json
{
  "schemaVersion": "skycd.catalog.v1",
  "payload": [ { "id": "file-1", "parentId": "root-1", "name": "Track.mp3", "type": "File", "size": 12345, "status": "loaned-out", "properties": { "Path": "C:\\Music\\Track.mp3" } } ],
  "catalogScope": [ { "category": "loans", "name": "activeLoans", "affectedCount": 1, "sample": "Alice" } ]
}
```

- `schemaVersion` must be `skycd.catalog.v1`.
- `payload` holds the catalog rows exactly as the host snapshot produced them.
- `catalogScope` is optional and appears only when scope data is present: virtual collections, custom
  statuses, active loans, borrowers, custom scan exclusion rules, and custom AI scan exclusions.
  Feature plugins supply these groups through `ICatalogAuxiliaryDataProvider`; the host serializes them
  with the entry payload so the saved file records the same data the preflight assessment reported.

When converting a JSON catalog to ASCD, tag and location definitions travel with the entries.
ASCD stores catalog metadata in a `# skycd.metadata ` comment followed by a JSON object with string
keys. Readers that predate this metadata still read the entry records. Keep the source file and
review any other reported losses. See
[sdk-contracts.md](sdk-contracts.md#catalog-data-loss-preflight-sdk-30).
