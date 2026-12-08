# Ownership and account CLI commands

The [Software License Inventory plugin](https://github.com/SkyCD/SkyCD.Plugin.Feature.LicenseInventory)
adds software license and subscription inventory commands to the SkyCD CLI. Commands are plugin-defined (`ICliPluginCapability`) and
discovered like any other plugin capability; no changes to the host command tree
were needed. Global `--json` output is honoured through the `ISupportsJsonOutput`
contract: the host sets it before dispatch, and the command emits JSON instead
of human-readable text.

## Account provider plugins

`SkyCD.Plugin.Feature.LicenseInventory` supplies the shared CLI and store. Providers are separate
assemblies that implement `IAccountSyncProvider`; no provider ships in the core repository.
Install Software License Inventory and the desired providers from the Marketplace. Enable provider
plugins to use them with `sync`. Enabled account sessions appear in **Add to list → From Internet**
alongside the built-in protocols.

For a manual upgrade, replace the old core assembly with `SkyCD.Plugin.Feature.LicenseInventory.dll`
and use the current Internet Source assemblies for any separate providers.

A provider implements `IAccountSyncProvider : IPluginCapability` from
`SkyCD.SDK.Capabilities.Accounts`. Its public implementation must
have a parameterless constructor for assembly discovery. The provider declares
`ProviderId` and `DisplayName` and normalizes imported rows into shared
`LicenseRecord` and `SubscriptionRecord` contracts. Provider IDs must be unique
among enabled providers; ambiguous IDs fail before modifying the store.

The CLI host supplies discovered providers through `IAccountSyncProviderConsumer`.
`sync <provider-id>` resolves those capabilities dynamically; adding a provider
requires no changes to the CLI or shared accounts plugin. Providers depend only
on the abstractions package, with no dependency on the shared accounts plugin.
Assembly metadata and implemented capability types provide discovery information;
no plugin manifest is needed. The existing `IAccountConnector` capability remains
available for account connection; offline normalization does not imply a login.

## Shared SDK contracts

Public account contracts are documented here. Their source files suppress only
CS1591 (missing XML documentation) locally; other compiler diagnostics remain
subject to the existing CI warning-as-error policy.

| Contract | Members and behavior |
| --- | --- |
| `IAccountSyncProvider` | `ProviderId` is a unique, case-insensitive routing ID; `DisplayName` is the human-readable provider name. `NormalizeLicenses` and `NormalizeSubscriptions` convert imported rows to canonical records. Unsupported record kinds return an empty list. |
| `IAccountSyncProviderConsumer` | The host sets `Providers` to the account sync capabilities from enabled, discovered plugins before CLI execution. |
| `ImportedAccountRow` | `Product`, `Seats` (default 1), optional `ExpiresUtc`, optional `RenewsUtc`, and optional `Notes` describe an imported entitlement. |
| `LicenseRecord` | Required `Id`, `Provider`, and `Product`; `Seats` defaults to 1. Optional `ExpiresUtc` and `Notes` describe a license. `EvaluateStatus(asOf)` returns `no-expiry`, `expired`, `expiring` (within 30 days), or `active`. |
| `SubscriptionRecord` | Required `Id`, `Provider`, and `Product`; `Seats` defaults to 1. Optional `RenewsUtc` and `Notes` describe a subscription. `EvaluateStatus(asOf)` returns `no-renewal`, `expired`, `expiring` (within 30 days), or `active`. |
| `AccountNormalization` | `Slug(value)` trims and lowercases product text and normalizes separators. `BuildId(providerId, kind, product)` creates a deterministic identifier. `ResolveName(product, codeMap, fallbackKind)` maps known product codes and preserves unknown names. |

## Commands

All commands accept `--store <accounts.json>` to select the account database
(default: `%LocalAppData%/SkyCD/accounts.json` on Windows,
`~/.local/share/SkyCD/accounts.json` on Linux/macOS). The store is a plain JSON
file written atomically, so it stays usable by scripts and editable by hand.

```bash
skycd sync <provider-id> [--from <records.json>] [--store <accounts.json>]
skycd list licenses [--store <accounts.json>]
skycd list subscriptions [--store <accounts.json>]
skycd export inventory [--store <accounts.json>] [--out <inventory.json>]
```

Append the global `--json` flag to `sync` and `list` for machine-readable output;
`export inventory` always writes JSON (to standard output, or to `--out`).

## Sync semantics

`sync <provider>` reconciles that provider's records: imported rows are
normalized (known product codes map to
display names; unknown values pass through), deduped by deterministic IDs, and
merged into the store with per-record add/update counts. Imported records replace existing records with the same ID; records with other
IDs remain in the store. Statuses are derived at
read time (active/expiring/expired, or no-expiry/no-renewal), never stored.

The optional `--from` file holds a JSON array of
`{ "product": "...", "seats": n, "expiresUtc": "...", "renewsUtc": "...", "notes": "..." }`.
Missing files and invalid rows fail with exit code 2 and a message; store IO
failures fail with exit code 3.

## Covered by this plugin

- Each provider manages licenses, subscriptions, or both, and is installed and
  enabled separately.
- `list licenses` / `list subscriptions` print tables or `--json` arrays with
  derived statuses.
- `export inventory` writes `{ version, exportedAtUtc, licenses, subscriptions }`.

## MAGIX Service Center

Install and enable [MAGIX Internet Source](https://github.com/SkyCD/SkyCD.Plugin.InternetSource.Magix)
from the marketplace. In the desktop app, choose **Add to list → From Internet → MAGIX**.
Set or unlock the catalog password when prompted, then complete sign-in in the isolated
MAGIX browser window opened by the plugin.
The browser closes when SkyCD has read the registered product names.

MAGIX uses the same remote scanner and Internet source refresh settings as FTP.
MAGIX keeps and renews its sessions in plugin storage protected by the catalog
password. Imported folders contain a source reference. When refresh requires a
new login, the plugin opens its sign-in window during manual refresh.

Installer entries retain their links and serial numbers. Manuals and other
downloads are separate files. If the session expires, SkyCD keeps the last
successful catalog contents and reports that sign-in is required. Reconnect
to the same MAGIX account to resume refresh. A different account receives a
separate source identity.

The CLI file import providers continue to sync against local records.
