# Ownership and account CLI commands

The [Software License Inventory plugin](https://github.com/SkyCD/SkyCD.Plugin.Feature.LicenseInventory)
adds software license and subscription inventory commands to the SkyCD CLI. Commands are plugin-defined (`IConsolePluginCapability`) and
discovered like any other plugin capability; no changes to the host command tree
were needed. Global `--json` output is honoured through the `IConsoleCommandJsonOutput`
contract: the host sets it before dispatch, and the command emits JSON instead
of human-readable text.

## Inventory data

Install Software License Inventory from the Marketplace. Its import, normalization, license and subscription
models and storage belong to the plugin. The `sync` command accepts a provider ID chosen by the user to label
imported records. The desktop **Tools → Collect licenses from catalog** command also reads entries carrying
`skycd.account_record_id`, `skycd.account_provider` and `skycd.account_product` properties.

Internet source plugins supply their own account sessions and publish ordinary catalog items through the SDK live
source capability. They can provide these account properties for inventory collection.

## Commands

All commands accept `--store <accounts.json>` to select the account database
(default: `%LocalAppData%/SkyCD/accounts.json` on Windows,
`~/.local/share/SkyCD/accounts.json` on Linux/macOS). The store is a plain JSON
file written atomically, so it stays usable by scripts and editable by hand.

```bash
skycd sync <provider-id> --from <records.json> [--store <accounts.json>]
skycd list licenses [--store <accounts.json>]
skycd list subscriptions [--store <accounts.json>]
skycd export inventory [--store <accounts.json>] [--out <inventory.json>]
```

Append the global `--json` flag to `sync` and `list` for machine-readable output;
`export inventory` always writes JSON (to standard output, or to `--out`).

## Sync semantics

`sync <provider>` reconciles that provider's records: imported rows are
normalized and deduped by deterministic IDs, and
merged into the store with per-record add/update counts. Imported records replace existing records with the same ID; records with other
IDs remain in the store. Statuses are derived at
read time (active/expiring/expired, or no-expiry/no-renewal), never stored.

The `--from` file holds a JSON array of
`{ "product": "...", "seats": n, "expiresUtc": "...", "renewsUtc": "...", "notes": "..." }`.
Missing files and invalid rows fail with exit code 2 and a message; store IO
failures fail with exit code 3.

## Covered by this plugin

- Imported records are grouped by their provider ID.
- `list licenses` / `list subscriptions` print tables or `--json` arrays with
  derived statuses.
- `export inventory` writes `{ version, exportedAtUtc, licenses, subscriptions }`.

## MAGIX Service Center

Install and enable [MAGIX Internet Source](https://github.com/SkyCD/SkyCD.Plugin.InternetSource.Magix)
from the Marketplace. Choose **Add to List → From Internet → MAGIX** and select a saved account or
sign in with another one. The plugin protects the saved browser session with the catalog password.

Open the imported folder and use **Refresh** (F5) to update the current view from MAGIX.
Use **Tools → Sign out of MAGIX** to clear the account's saved session. Signing out leaves the
imported entries in the catalog.
