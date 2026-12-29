# Repository Guidelines

## Mandatory Workflow Rules
1. Unless the user explicitly specifies otherwise, before every new PR fetch `origin/main` and create a new branch from that updated remote branch. For every issue: implement the fix on that branch and open a PR.
2. Before opening any PR: verify the project compiles successfully.
3. If multiple issues are requested: solve each issue in a separate branch.
4. Exception for sub-issues: if tasks are sub-issues of one larger feature, create PRs into the shared feature branch.
5. If a PR targets a feature branch: also create an additional PR from that feature branch into `main`.
6. Do not include temporary/debug scripts in commits or PRs.
7. Each commit message must begin with `[XXX]` where `XXX` is the issue number solved by that commit.
8. Before each commit, verify `dotnet format SkyCD.slnx --verify-no-changes --verbosity minimal` passes. If it fails, fix the formatting issues before committing.
9. PR descriptions must clearly state what issue they solve, using format "Fixes #XXX: [issue title]" at the beginning. Use GitHub-supported closing keywords so the issue is linked and automatically closed when the PR merges into the default branch. Do not use "Solves #XXX", which GitHub does not recognize as a closing keyword. For PRs targeting a feature branch, include the closing reference in the feature-to-main PR as well.
10. Before implementing new functionality or substantial custom code, consider whether an existing NuGet package provides equivalent functionality. Prefer a suitable, maintained package when it meaningfully reduces custom code and maintenance without compromising required behavior. Check its functional fit, maintenance status, and .NET 10 compatibility, and verify that both the package and its direct and transitive dependencies comply with the Trivy license gate in `docs/legal/dependency-policy.md`. Do not add a package merely because one exists; retain custom code when no suitable compliant alternative is available or package adoption would add unnecessary complexity.
11. After each code change, if the build fails, do not commit the changes.
12. If possible, everytime write integration tests for new functionality
13. Prefer custom exception types over generic exceptions where practical. Custom exceptions must keep predefined message templates, allow only parameter differences, and be defined one class per file.
14. When the user asks for a fix, look for an existing GitHub issue. If none covers the fix, create one before implementing the fix.
15. Upload screenshots and other reference files directly as attachments to the GitHub issue or an issue comment. Do not create a branch, commit the files, or open a PR just to attach them.
16. Route contracts and data shared between the SkyCD app and plugins through the published `SkyCD.SDK`. Define plugin-facing interfaces, callbacks, and data types in the SDK. Keep host implementation details, including discovery, in the app. Apply this rule to bundled plugins as well because they may move to separate repositories. A plugin-facing contract must be usable without referencing a host implementation assembly. Keep code that only the app uses in the app, and code that only a plugin uses in that plugin.
17. If an issue needs no code change, do not open a PR to store findings or documents. Record the analysis and decision directly in the issue (comment or body) and close it when resolved. PRs must contain actual code changes, not non-code artifacts.
18. Attach screenshots, videos and other binary media to a pull request directly as GitHub attachments: upload the file through the GitHub web UI into the PR description or a PR comment editor, then reference the returned attachment URL. Never commit such files to the repository, including under `docs/screenshots/`, and never create a branch or commit only to carry them. Use the browser skill for the upload; fall back to the computer-use skill when browser automation is unavailable.
19. Do not commit Python scripts, including extensionless scripts with a Python shebang. Implement scripting logic that needs to be checked into the repository as a .NET 10 tool under `tools/`.
20. When one plugin needs a service from another, use the existing plugin service container. Put the capability contract and any shared data types in `SkyCD.SDK`. Have the provider expose the capability and the consumer declare each dependency with `RequiredPluginAttribute` and request `IPluginServiceContainer` in its constructor. Keep provider IDs in the plugins and avoid adding host-specific provider registrations, assembly-binding rules, or references to provider implementations for new dependencies.

## Project Structure (SkyCD)

- `src/SkyCD.App`: executable project for the Avalonia desktop app and CLI, including shared runtime code.
- `src/SkyCD.UI`: UI resources and controls. The app owns the desktop icon adapter and uses `SkyCD.IO.IconResolver` and `SkyCD.UI.Imaging` for shared icon resolution and imaging. Shared formatting comes from `SkyCD.Text.Formatting`.
- `src/SkyCD.App/Core`: shared host services, document models, catalog repository adapters, Couchbase Lite registration, and plugin discovery, loading and execution. Persistence contracts and their Couchbase Lite implementation come from the published SkyCD database libraries.
  See the [catalog code map](docs/architecture/core-catalog-layout.md) for import, save, persistence, and file-format dispatch.
- `src/SkyCD.App/DependencyInjection`: DryIoc composition and service resolution. `Registrators/` contains
  service registrations and `Scopes/` owns child containers managed at runtime.
- `src/SkyCD.App/Cli`: command-line entry point and commands.
- `Plugins/`: bundled implementations and shared source; standalone plugins and the [plugin SDK](https://github.com/SkyCD/SkyCD.SDK) live in their own repositories.
- `tests/`: test projects grouped by component, with shared fixtures in `SkyCD.TestSupport`.
- `tools/`: build, validation, release and maintenance tools.
- `docs/`: start with the [documentation index](docs/README.md).

Each new SkyCD NuGet package must have its own repository. Implement and publish it from that repository.

## Plugin Configuration Forms
- Define plugin-owned configuration and source setup form layouts in Avalonia XAML (`.axaml`), including fields, actions, and templates for repeated content. Use C# for view models, validation, persistence, and event handling.
- Apply this rule to bundled and first-party Marketplace plugins. Continue using the SDK schema for configuration forms rendered by the host.

## Plugin Project Layout
Every project under `Plugins/` follows a
role-based layout; full rules and examples are in
[docs/plugins/plugin-project-layout.md](docs/plugins/plugin-project-layout.md).
- Root files are capability entry types and `AssemblyInfo.cs` only.
- Role folders: `Configuration/`, `Models/`, `Parsing/`, `Import/`, `Export/`, `Sources/`, `Views/`,
  `Exceptions/`; the namespace matches the path as `SkyCD.Plugin.<Name>.<Folder>`.
- Create a folder only when it holds a type; no empty scaffolding or `Misc/` buckets.
- Format-specific parents are nested folders with their own namespace and the same layout inside.

## Plugin Assembly Naming
Every first-party plugin project and its output assembly follow
`SkyCD.Plugin.<Kind>.<Subject>[.<Variant>]`; full rules and the kind list are in
[docs/plugins/assembly-naming.md](docs/plugins/assembly-naming.md).
- `<Kind>` is one of `FileFormat`, `Metadata`, `Preview`, `Config`, `Feature`, `Accounts`, `Ai`,
  `Volume` or `Sample`. `<Subject>` names the format, product, brand or feature the plugin adds.
- Name a plugin by the data or feature it produces, never by the capability interface it implements.
  `Menu`, `Modal` and `Cli` are host surfaces, not kinds, and must not name a production plugin.
- Multi-capability plugins use the primary-purpose precedence
  `FileFormat` > `Metadata` > `Preview` > `Config` > `Feature`.
- `Directory.Build.props` pins `AssemblyName` to `$(MSBuildProjectName)`; run
  `tools/scripts/ci/check-naming.ps1` to verify folder, project and assembly names.
- Keep existing `PluginId` values stable when renaming; id state is persisted.

## Host Workflow References
Plugin repositories reference shared host workflows and the host checkout by branch, never by
commit SHA (issue #2743); rationale and the gate are in
[docs/plugins/shared-release-workflow.md](docs/plugins/shared-release-workflow.md).
- Use `uses: SkyCD/SkyCD/.github/workflows/<name>.yml@main`, `repository: SkyCD/SkyCD` with
  `ref: main`, and `skycd-ref: main`. Keep third-party actions pinned by SHA.
- A SHA reference freezes the reusable body at that host revision, so a host CI fix reaches no
  caller until its pin is bumped; published-package reproducibility comes from the tag commit on
  `main`, the matching `v<PackageVersion>` tag and committed `packages.lock.json` files.
- Regenerate `packages.lock.json` against `main` when moving a repository off a pinned host
  revision, because locked restores compute host `Project` entries from that checkout, and set
  `SkyCdSdkVersion` to the host's own pin; a lower value fails with `NU1605`.
- Mirror host `main`'s `NuGet.Config` `<packageSources>` and `<packageSourceMapping>` into the
  caller, one source per package id; an unmapped id fails with `NU1101`.
- Run `tools/scripts/ci/check-workflow-pins.ps1` to verify; the shared release job runs it for the
  caller on `pull_request` and `merge_group`.

## UI Design Tokens
Spacing, typography and control metrics come from
[docs/implementation/issue-898-design-tokens.md](docs/implementation/issue-898-design-tokens.md).
- Reference `Sky*` keys from [`DesignTokens.axaml`](https://github.com/SkyCD/SkyCD.UI.Components/blob/v0.1.0-alpha.7/src/SkyCD.UI.Components/Styles/DesignTokens.axaml) (spacing ramp, type scale,
  corner radius, font family) instead of literal `FontSize`, `Spacing`, `RowSpacing` or
  `ColumnSpacing` values; use the `h1`/`h2`/`caption`/`body` classes for headings.
- `Margin`, `Padding` and control metrics follow the same rule: `SkySpaceXxs/Xs/Sm/Md/Lg/Xl/Xxl`
  for gaps and `SkyInsetXxs/Xs/Sm/Md/Lg`, the `SkyGap*` family and the composed role tokens for
  insets. A literal numeric `Margin`/`Padding` is rejected in every form (`8`, `8,6`, `16 12`, and
  `<Setter Property="Padding" Value="...">`); only a plain `0` stays inline, because it cancels an
  inset inherited from a shared style.
- When nothing existing fits, add a token to `DesignTokens.axaml` and name it after the ramp step it
  uses (`SkyGapTopMd`) or the surface it shapes (`SkyRowPadding`); never keep the number inline and
  never add a per-file exception to the gate.
- Dense legacy-parity dialogs use `Classes="compact"` instead of per-window font blocks.
- Colors use theme brushes, not hex values.
- Run `tools/scripts/ci/check-design-tokens.ps1` before committing UI changes.
- After a UI redesign, capture a screenshot of the running interface and include it in the final chat response.

## Button Layout
- In SkyCD and first-party plugins, match the Options Save button for text actions. Use `Classes="text-action"` for a 90-unit minimum and let longer localized labels determine the final width.
- Match the Options Toolbar editor actions for icon-, emoji-, image- or glyph-only buttons. Use `Classes="icon-action"` for a 32-unit width and provide a localized accessible name.
- Place field actions on the same row to the right of their input, or right-align them directly below it. Use a content-sized action column on a shared row. Right-align dialog actions.
- Buttons inside data-grid cells retain their grid-specific sizing and alignment. An Avalonia layout Grid does not exempt form buttons.
- Render and visually inspect changed views before opening a PR. Check field alignment, text and icon widths, and clipping at the smallest supported window size and with longer localized labels.

## C# Class Formatting

- Order class members by kind first: nested enums, nested structs, delegates, constants, fields,
  events, properties and indexers, constructors, methods, and then other nested types.
- Within each kind, order by visibility from most to least accessible: `public`, `protected internal`,
  `protected`, `internal`, `private protected`, and `private`. Sort by identifier using ordinal
  comparison within the same visibility, keeping overloads together.
- Leave one blank line between methods. Preserve field initializer dependencies and conditional
  compilation boundaries when reordering existing members.

## Build, Test, and PR Validation
- When the user explicitly asks to verify a feature, manually exercise its main workflows end to end in the running application and inspect the results. Automated tests supplement this check; report any workflow that could not be exercised.
- Restore: `dotnet restore SkyCD.slnx`
- Build (required before PR): `dotnet build SkyCD.slnx --configuration Release --no-restore`
- Test: `dotnet test SkyCD.slnx --configuration Release --no-build`
- Format check: `dotnet format SkyCD.slnx --verify-no-changes --verbosity minimal`

## License and Dependency Policy
- License policy source: `docs/legal/dependency-policy.md` (Trivy classification gate).
- CI rejects licenses that Trivy classifies as CRITICAL or HIGH: GPL/AGPL families, SSPL-1.0, and CC-BY-NC.
- Permissive and reciprocal licenses (MIT, Apache-2.0, BSD, ISC, Zlib, MPL-2.0, EPL-2.0, CDDL, LGPL) pass. Keep LGPL libraries separate and replaceable as described in the dependency policy.
- Unknown licenses are reported but do not fail the gate.
- Check direct and transitive dependency licenses; do not bypass or weaken these policy rules when evaluating a package.
- Standalone NuGet packages declare their own licenses. The app release supplies required notices for the files it distributes, including transitive dependencies. Follow [Release Notices](docs/legal/dependency-policy.md#release-notices).

# Hard requirements
- .NET 10

## Commit Guidelines
AI-generated commits should not include the 'Co-Authored-By' line unless explicitly instructed by the user.

## Plugin Discovery Rule
- Do not add or rely on `plugin.json` for plugin discovery.
- Plugin identity, metadata, and capabilities must be resolved from assembly data and implemented capability types.

## Internal File Format Properties
- Name new SkyCD-owned internal file format properties with the `skycd.` prefix followed by lower snake case, for example `skycd.status_name`. Keep them separate from user-defined properties and retain read compatibility with existing files.

## Translation keys
- Name a key by where the string appears: surface, then screen, then role. Surfaces are `common`, `menu`, `toolbar`, `dialog`, `window`, `column`, and `message`. Shared buttons such as Save and Cancel stay under `common`.
- Name the screen from the page or dialog that shows the string. A plugin options page is `options`, for example `window.options` and `message.options`. Use `general` only when the string has no more specific screen.
- Each segment is lower snake case. The lookup key stays dotted, for example `window.options.api_key`.
- Write catalogs as nested YAML, one map level per segment.
- When several strings belong to one control or one small feature, put them in one YAML object. Each leaf names the role, such as `button`, `hint`, `action`, or `title`. Do not encode that group in a flat leaf such as `test_button`. A result dialog title stays under `dialog`, and result text stays under `message`, even when the control lives on another surface.
- A string that is not part of such a group is still surface, screen, and a leaf that says what it is, such as a field label, a page title, or a standalone message. Do not invent a control object for it, and do not hide it in a catch-all leaf.
- Reading the key must show the role. A button, a hint, an in-progress action name, a dialog title, and a message do not share one leaf prefix.
