# AI content filter

The [SkyCD.Plugin.Filter.AiContent](https://github.com/SkyCD/SkyCD.Plugin.Filter.AiContent) plugin excludes files by content with a user prompt
evaluated by the installed AI backend (`SkyCD.Plugin.Ai.Acp` or
`SkyCD.Plugin.Ai.Provider`). It introduces the `Filter` plugin kind: content-based
exclusion applied while files are added or scanned (see
[assembly naming](assembly-naming.md)).

## Options page

The plugin contributes one **AI filtering** page under the **Scan exclusions** group in
Options. The page offers a choice of the installed configured AI services (either
backend appears there once installed and enabled) and a prompt field below it that fills
the remaining page space. The prompt field accepts dropped files: each dropped file name
is appended to the prompt text on its own line.

While the prompt is not empty, every added file is sent to the selected backend with the
prompt and excluded when the verdict is `EXCLUDE`. An empty prompt disables the filter.

## Evaluation

- The request carries the file name, size, MIME type and a bounded text head (up to 32 KiB)
  for readable local files. Unreadable, binary or remote files are judged from their
  metadata alone.
- Instructions append a fixed verdict contract to the prompt: the backend must reply with
  exactly one word, `EXCLUDE` or `INCLUDE`. An unknown target id falls back to the first
  available target.
- Every failure fails open: a missing backend, an evaluation error or an unrecognized
  verdict keeps the file, and only an explicit exclude verdict drops it. Skipped files are
  reported through the adding progress log with the `content-filter` stage.

## Contracts

The shared capability lives in `SkyCD.SDK.Scanning.ContentFiltering`.
The host uses the SDK contract to aggregate every enabled capability in `ContentFilterExtensionManager`; the desktop import funnel
(`AddImportedDocumentsAsync`) consults it before metadata staging. The plugin receives
the host’s `IArtifactIntelligentServicesProviderCapability` through its constructor, so either AI backend
works without the filter knowing which one is installed.

## Custom filters

Implement `IContentFilterCapability` to supply a filter through normal plugin discovery.
`ShouldExcludeAsync` takes the filename, optional local path, size, and MIME type.
Unknown MIME types are passed as `application/octet-stream`.
The host calls enabled filters until one returns true to exclude the file. A filter
can manage its own options and return false for files it does not exclude.
