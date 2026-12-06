# Project memory

## Product intent & audience

- Desktop-style application with an Options area containing a **Scan Performance** settings page, including a **Worker Count** setting (scan concurrency).
- Audience: end users configuring scanning performance; exposed to low-level controls (worker count) but expected to see sensible defaults ("Automatic").

## Brand personality & voice

- Inferred: utilitarian, settings-oriented UI; concise labeling. No explicit voice guidance established yet.

## Visual design & UX direction

- Options pages use dropdown/select controls with two-way binding (pattern resembles Blazor/Avalonia-style bindings).
- UX pitfall identified: dropdowns should never render an empty selection when valid options exist — controls that load choices asynchronously must initialize selection after choices become available.
- Settings pages should distinguish "Automatic" from "Manual" modes for numeric performance settings.

## Decisions, constraints & rationale

- Worker Count must default to **Automatic**, not blank. Root cause: dropdown bound before choices were populated; fix initializes selection to Automatic once choices load.
- Preserve an existing **Manual** selection during choice refresh — do not overwrite user-chosen values.
- Regression test added covering default selection on the Worker Count dropdown.
- Workflow preference: changes go on a new branch created from `main`, submitted as a PR, with the assistant added as **co-author** in the commit.
- User followed Bolt's GitHub integration doc and created the new branch; remaining flow established: Bolt auto-commits/syncs to the branch → PR opened manually in GitHub (base `main`). Co-author is added at the commit level and requires a name + verified email.
- If branch syncing doesn't appear in GitHub, the project owner must reauthorize the GitHub app.
- Environment constraints: workspace had no .NET SDK (tests could not run). Verify tooling availability before promising Git/PR/test actions.

## Open questions & assumptions

- Assumed "Automatic" is the correct stored default (resolver tests suggested the setting already defaults to Automatic; only the UI display was blank) — confirm with tests once SDK available.
- Unresolved: which other dropdowns/settings pages share the same initialize-after-load pattern and may need the same fix.
- Unresolved: PR conventions (branch naming, PR template) — confirm once the PR flow completes.
- Unresolved: whether co-author trailer was actually applied to the fix commit.