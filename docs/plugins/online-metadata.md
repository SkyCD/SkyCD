# Online metadata sources

Install **GenDesc** from the SkyCD Marketplace to use its template editor and generation commands. Its existing settings and templates are reused after installation.

Description generators such as GenDesc templates render user-editable text from facts
collected on public web sites. The site lookup itself is not part of the generator: each
site is a separate `Metadata` plugin that implements `IMetadataGathererCapability`, so
every source can be installed, disabled, replaced and versioned on its own.

## Host aggregate

`IMetadataGathererCapability` (namespace `SkyCD.SDK.Scanning.Metadata.Gathering`) exposes:

- a stable `SourceId` (`wikipedia`, `imdb`, `anidb`, `ann`), shared with saved
  generator settings and template variables;
- a `DisplayName` for diagnostics;
- the `KnownHosts` it owns, so a pasted URL can be attributed to the right source;
- `GatherAsync(MetadataGatheringInput, IDictionary<string, object>, CancellationToken)`, which receives a
  source `Path` (filesystem path or URL) and editable properties. Providers derive search terms from available catalog metadata. Write named facts into those properties and return provenance through
  `MetadataGatheringResult.Success`, or report a lookup failure through
  `MetadataGatheringResult.Failure`. Caller cancellation propagates.

Online providers use the `Lookup` scope. Providers that offer candidates in the Fill missing
data wizard also implement `IMetadataSuggestionsCapability`.

`OnlineMetadataExtensionManager` (host) aggregates enabled sources and resolves their
prerequisites. Plugins can declare `SkyCD.Metadata.Priority` (integer, default zero)
and `SkyCD.OnlineMetadata.Requires` (a source ID) with assembly metadata. Higher priority
runs first, with request order breaking ties. The first-party MIME type detector declares
`1000`, OpenSubtitles declares `950`, and the `951`-`999` band is reserved for additional
MIME detection and correction plugins. Both the file and online stages read the same
priority attribute, so detection and correction run first by priority alone, without a
declared dependency between the plugins. A plugin can also declare
`SkyCD.Plugin.Replaces` with the ID of a plugin it splits or supersedes. The host suppresses
the replaced plugin only when installed replacements serve every online metadata source it
provided, carries the saved enabled state over to each replacement that has no explicit
choice, and hides the replaced plugin from Options while the replacement stays installed. The manager merges facts with
first-source-wins precedence, isolates
each lookup with a per-source timeout, and records per-source outcomes for provenance. A
source that fails or times out contributes no facts and never blocks the others. Discovery
and registration read only assembly metadata and capability properties; no source performs
network access until a generation pass explicitly asks for it.

The AI description pass captures facts host-side. When generation runs, `AiDescriptionService`
selects enabled sources, looks up the entry in the application language, and stores the merged
facts as a host-owned media-cache record keyed by the entry fingerprint. The generator receives
the facts as `online-metadata` parts. Reading a stored description, skipping an unchanged entry
and plugin discovery never contact a source.

Local file scans record a MIME type from the file extension. Install **MIME Type Detection** from
the Marketplace to refine generic types from the file's leading bytes during metadata-enabled scans.
Install **NFO Sidecar Metadata** from the Marketplace to capture an IMDb, AniDB, or
Anime News Network ID and video description from a same-name XML `.nfo` sidecar during a metadata-enabled scan.
The cached IDs remain available when the source is offline. Configure the API key on
the OpenSubtitles page in Options to enable hash lookups.
The OpenSubtitles plugin runs before web enrichment at priority `950`, after the MIME
type detector has refined the file type. SkyCD accepts only hash-confirmed
results that agree on the IMDb IDs and caches the result
by entry fingerprint. Two independently identified neighboring episodes with the same
filename series stem can supply a series ID when the current episode has no direct match.
The series ID does not establish the current episode ID.

The catalog metadata workflow requires OpenSubtitles for AniDB, Anime News Network and
Wikipedia. IMDb can use a cataloged ID with OpenSubtitles disabled. An unresolved
episode skips Wikipedia title lookup. Automatic Wikipedia lookup requires a single
exact-title article with compatible work type and genre evidence in the lead.
Confirmed Wikipedia article URLs can be fetched directly.

For video files, the Fill missing data wizard uses enabled IMDb, AniDB and Anime News
Network suggestion providers even when description generation and OpenSubtitles are
disabled. Providers receive the filename and metadata properties and can suggest a
scanned provider ID without running a title search. IMDb suggestions require
confirmation. AniDB and Anime News Network search by title only when existing
metadata identifies the video as anime. The wizard can automatically save a sole
exact title match from either provider. The video page allows a candidate
selection or manual ID entry. Blank inputs skip the provider. The wizard stores
`ImdbId`, `AniDbId` and `AnimeNewsNetworkId` independently and uses them for
direct lookups.

Two independent plugins use current cataloged file metadata and replace the earlier
combined Music and Book Lookup plugin. Each has an Options page that explains the media it
applies to, the identifying metadata it needs, the network request it makes and the plugin
it depends on.

- **MusicBrainz** (`skycd.metadata-musicbrainz`) applies to audio files. It requires the
  Audio metadata plugin and stays disabled while that plugin is missing or disabled, so it
  runs after the audio scan has captured recording metadata. It looks up a captured
  recording ID, or otherwise requires a unique exact title and artist match.
- **Open Library** (`skycd.metadata-openlibrary`) applies to ebooks and comics. It requires
  the EBook and EComic metadata plugins and stays disabled while either is missing or
  disabled, so it runs after those scans have captured book or comic metadata. It looks up
  a checksum-valid ISBN from the EBook scan, or requires a unique exact title and author
  match. A comic uses the series or title and its writer.

Only the necessary public lookup terms are sent. Both plugins are rate-limited to one
request per second. The source file can be disconnected once its metadata is cached.

Install the online metadata plugins from **Options → Plugins → Browse**.
Each plugin is distributed from its own repository and versioned through its marketplace feed.

## Source plugins

| Plugin | Source id | Hosts | Facts |
| --- | --- | --- | --- |
| [SkyCD.Plugin.Metadata.MusicBrainz](https://github.com/SkyCD/SkyCD.Plugin.Metadata.MusicBrainz) | `musicbrainz` | `musicbrainz.org` | Track title, artist, recording ID |
| [SkyCD.Plugin.Metadata.OpenLibrary](https://github.com/SkyCD/SkyCD.Plugin.Metadata.OpenLibrary) | `openlibrary` | `openlibrary.org` | Book or comic title, authors, matched ISBN |
| [SkyCD.Plugin.Metadata.OpenSubtitles](https://github.com/SkyCD/SkyCD.Plugin.Metadata.OpenSubtitles) | `opensubtitles` | `opensubtitles.com` | Release-hash identity with IMDb title and optional series ID |
| [SkyCD.Plugin.Metadata.Wikipedia](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Wikipedia) | `wikipedia` | `wikipedia.org` | JSON REST summary or action-API extract: title, plot, image, description-as-genre |
| [SkyCD.Plugin.Metadata.Imdb](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Imdb) | `imdb` | `imdb.com` | JSON-LD/Open Graph: title, genre, year, runtime, director, cast, rating, original title |
| [SkyCD.Plugin.Metadata.AniDb](https://github.com/SkyCD/SkyCD.Plugin.Metadata.AniDb) | `anidb` | `anidb.net`, `anidb.info` | XML API: title, original title, type, episodes, runtime, studio, director, cast, genre, year, rating, synopsis |
| [SkyCD.Plugin.Metadata.AnimeNewsNetwork](https://github.com/SkyCD/SkyCD.Plugin.Metadata.AnimeNewsNetwork) | `ann` | `animenewsnetwork.com` | meta/JSON-LD plus profile table: type, episodes, runtime, studio, staff, synopsis |

AniDB and Anime News Network use an explicit provider record URL or the corresponding provider
ID, including IDs captured during scans. IMDb and Wikipedia also support title queries.
AniDB title suggestions use its gzip-compressed XML title dump, cached in memory for 24 hours.
The index matches normalized titles case-insensitively, deduplicates by AniDB ID, and allows a
sole exact match to be applied automatically. A scanned ID bypasses title search; otherwise
the entry must be classified as anime before title suggestions run.

AniDB fetches the selected record through the XML HTTP API, not the public HTML page, and
spaces requests at least four seconds apart. It accepts an owned `/anime/{id}` URL or a
stored `AniDbId` or `ScannedAniDbId`, requires a video MIME type, and publishes only nonempty
facts. `Runtime` is included only when all standard episodes have the same length. The
public record URL is returned as provenance. Anime News Network and IMDb parse HTML with
AngleSharp (MIT). Wikipedia uses JSON.

## Consumer settings

GenDesc no longer configures online sources itself. The AI description flow captures the
facts with the entry and stores them in the catalog entry and the media cache. GenDesc then
reads the selected entry's **stored media properties** directly through the injected
`ICatalogCollection`: every template variable is a stored property key, and its value is the
stored value. No host aliases are synthesized and no separate metadata cache is merged, so
a variable renders only when the entry actually stores that property. GenDesc picks a
template by kind, MIME type, extension, category and language, and derives the category
from those same stored properties; it reads no generation settings of its own beyond the
user template directory.

### Template variables are stored property keys

The bundled `.nfo` and description templates and the template-editor variable list use the
stored property keys:

| Variable | Source |
| --- | --- |
| `Name`, `Size`, `FullName`, `LastWriteTime`, `CreationTime`, `Attributes`, `IsReadOnly` | File properties written by the scan |
| `Title`, `Year`, `Genre`, `Plot`, `Director`, `Cast`, ... | Media properties stored on the entry |
| `mimetype`, `ContentType` | The resolved file type stored on the entry |
| `Category`, `CategoryTitle` | Derived by the plugin from the stored properties |

Custom templates that depended on the earlier host-generated aliases (`FileName`,
`Extension`, `MimeType`, `SizeBytes`, `Path`, `Directory`) or on cache-only `Metadata.*`
values must be updated to read stored property keys instead: use `Name` for the file name,
`Size` with the `filesize()` helper for the human-readable size, and `mimetype` (or
`ContentType`) for the file type. A template that referenced a value that was never stored
on the entry renders that variable as empty, exactly as before for any missing fact.

The stored record keeps the merged facts next to two provenance fields,
`OnlineMetadataSources` and `OnlineMetadataSourceUrls`. The fetched document URL is recorded
only there; it is never copied into a fact, a template variable or a generated description.
An empty pass replaces earlier facts instead of letting a description render stale values.

Because facts are captured before generation, disabling a source plugin changes what the
cache can contain but never affects an `.nfo` or description rendered from facts that are
already stored; generation runs offline from local data. A source that fails or times out
contributes no facts and never blocks the description pass.

## Shared NFO layouts

In **Options → GenDesc templates → Info files**, select a site to edit its base NFO.
Use named blocks for anything a category or language may override.

```text
{{ block header }}
{{ Title }}
{{ endblock }}

{{ block details }}
{{ Name }}
{{ endblock }}
```

On a category's language template, put `{{ extends }}` on the first nonblank line
to use that site's base. Define only the blocks you want to change. Use
`{{ parent() }}` inside a block to insert its base content.

```text
{{ extends }}
{{ block details }}
{{ parent() }}Runtime: {{ Runtime }}
{{ endblock }}
```

Place each block directive on its own line. The preview assembles the NFO using
the current drafts, and **Save** in Options persists the templates. The NFO
preview uses DOS code page 437 and fits up to 80 columns without wrapping.
Generated files retain their UTF-8 encoding.

## Translating template values

GenDesc requires the Translation plugin. If the plugin is installed but disabled, Options
asks whether to enable both plugins together. Choose Google Cloud Translation, DeepL API Free,
DeepL API Pro or Microsoft Translator on the **Translations** Options page. The page shows
the environment variable to configure for the selected provider.

Use `{{ Plot | translate }}` to translate a value into the selected template's language.
Only marked values are sent during generation. The editor preview uses sample data and
performs no Google requests. Lithuanian defaults mark plot and requirements text.
