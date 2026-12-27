# Localization

SkyCD uses a shared `ILocalizationService` for presentation code and an Avalonia
`TranslateExtension` for XAML. The `SkyCD.UI.Localization` NuGet package provides
the service, YAML catalog loading, language packs, and Avalonia bindings.
SkyCD ships its own translation catalogs. [`LocalizationServiceRegistrator`](../src/SkyCD.App/DependencyInjection/Registrators/LocalizationServiceRegistrator.cs)
registers the shared service and loads the embedded host catalogs. The host adapters in
[`SkyCD.App/Core/Localization`](../src/SkyCD.App/Core/Localization) load plugin catalogs
and resolve translated plugin exceptions using the contracts in
`SkyCD.SDK.Localization`.

Core translations are shipped as filesystem YAML packs with embedded fallback resources. I18Next.Net resolves one
language namespace at a time (requested language, then its parts, then English) and caches the parsed trees;
SmartFormat handles parameter substitution and plural forms. Lepo's WPF
localization components were rejected because SkyCD uses Avalonia, rather than
WPF; adding WPF-specific bindings would not provide the required UI integration.

## Adding and using strings

Use stable semantic keys without any namespace prefix. Group each string by
the surface a person sees, then the screen, then a short name. Shared actions
that appear on many screens of the same catalog (`Save`, `Cancel`, `Close`)
live under `common`. YAML is nested so the groups stay readable:

```yaml
common:
  save: Save
dialog:
  location:
    new_title: New location
    latitude: Latitude
message:
  location:
    created: Location "{0}" created.
selectionCount: '{0} {0:plural:item|items} selected'
```

The lookup key is the dotted path: `dialog.location.new_title`. Each segment is
snake_case. Surfaces are `common`, `menu`, `toolbar`, `dialog`, `window`,
`column`, and `message`. The screen name matches the view (`location`,
`contacts`, `options`). A flat dotted key such as
`dialog.location.new_title: New location` still loads.

Keep English (`en`) complete. Add equivalent keys to each supported culture's
resource, and quote strings containing YAML syntax or SmartFormat placeholders.
Do not concatenate translated sentence fragments: give translators the complete
message and pass changing values through `Format`.

Call `Get("namespace.title")` for plain text or
`Format("namespace.selectionCount", count)` for parameterized text. Code that
works inside one namespace uses a scope instead, so the domain is selected once:
`ForNamespace("plugins.feature.gendesc").Get("menu.catalog.nfo")`. Core XAML
references typed key constants:

```xml
<Button xmlns:i18n="clr-namespace:SkyCD.UI.Localization;assembly=SkyCD.UI.Localization"
        xmlns:componentText="using:SkyCD.UI.Components.Localization"
        Content="{i18n:Translate {x:Static componentText:UiKeys.Cancel}}" />
```

The extension also accepts a literal key such as
`{i18n:Translate namespace.title}`. For a short key, pass the namespace
explicitly: `{i18n:Translate ui.Cancel, Namespace=core.ui}`. Plugin views bind
the `Namespace` property to the plugin's `*Keys.Namespace` constant.
It returns a binding to the shared service's indexer, so existing views update
when the selected culture changes.
Presentation code should depend on `ILocalizationService` where practical.

`SetCulture(CultureInfo)` changes the active culture and notifies bindings.
Lookups try the exact culture, then its parents, then English. A missing key is
returned unchanged, making incomplete translations visible without hiding the UI.
An explicit culture passed to `Get` only controls that lookup.

## Filesystem language packs and Options

The `SkyCD.UI.Components` package owns the labels used by reusable controls.
SkyCD registers those catalogs with `ComponentTranslations.Register` before
adding its desktop and CLI catalogs from `SkyCD.App/Translations/Presentation`.
Application entries can override component defaults. When changing a shared
control label, update the corresponding SkyCD entry when the app overrides it.
The desktop plugin management screen ships its own labels in
`SkyCD.App/Translations/*-PluginOptions.yaml`. The app build copies those files
into the same culture directories so language-pack overrides keep using the
existing keys.

The build and publish output includes `Data/i18n/{culture}/*.yaml`, for example
`Data/i18n/lt/lt-UI.yaml`. Each directory name is a .NET culture code. The YAML
files contain local keys such as `common.cancel: Atšaukti` (omit the `core.` prefix).
Optional `_name` and `_flag` entries supply the picker display name and emoji;
otherwise the culture's English name and a globe are used. Keys must be unique
across a pack's files. A malformed or unreadable pack is skipped with a warning;
empty and metadata-only packs are not offered.

Add a new culture directory to the deployed `Data/i18n` folder to offer another
language without rebuilding. The host discovers packs at startup. Embedded
resources supply missing strings, and English is available even when the language
directory is absent or corrupt. Plugin translation namespaces remain independent.

Options uses `GetAvailableLanguages()` and applies `SetLanguage(code)` as soon
as the selection changes. Cancel, Escape, or closing the window restores the
previous culture; OK saves the culture code in application settings. Startup
applies that code before constructing the main window. Legacy saved display
names are accepted; an unavailable saved pack falls back to English with a
warning. `SetCulture` remains available for explicit culture selection and
plugin formatting; it does not validate filesystem pack availability.

## Plugin translations

An assembly-discovered capability can receive `ITranslationService` in its
constructor and call `RegisterCatalog` with an `EmbeddedTranslationCatalog`.
The host publishes catalogs from successfully activated capabilities. The
service also provides scoped `Get` and `Format` lookups. Embed one YAML file
per culture under the
catalog's resource prefix, such as `Translations/en.yaml`. The host reads
the requested culture on demand and registers it under an i18next namespace
derived from the plugin assembly name (`SkyCD.Plugin.<Kind>.<Subject>` becomes
`plugins.<kind>.<subject>`, for example `plugins.metadata.opensubtitles`); assemblies
outside that convention keep the legacy `plugins.{PluginId}` namespace. For example,
namespace `plugins.sample.reader` and local YAML key `title` produce the full lookup key
`plugins.sample.reader.title`. Plugin code does not concatenate that prefix: key
classes hold short keys plus the derived `Namespace` constant and resolve lookups
through `ILocalizationScope` (`Keys.Text.Get(Keys.Title)`), with XAML passing the
same namespace to `TranslateExtension`.

Providers can be registered after startup or after a culture has been selected.
Registering an existing namespace replaces that provider, including removal of
keys no longer supplied. Unregistering removes only that namespace. Distinct
plugin namespaces keep identical local keys isolated. The desktop host registers
catalogs for compatible discovered plugins so Options can show translated labels
as soon as a plugin is enabled in the dialog. Catalogs leave the registry when
the plugin is no longer available. Discovery uses assembly metadata.

For desktop plugins using `SkyCD.UI.Localization`, resolve configuration titles and group labels when the `Configurations` property
is read so changing the app language can refresh the Options sidebar.

Metadata field labels are looked up per field. The host first consults the
plugin that captured a value, using a `metadata.<Key>` entry in that plugin's
namespace (resolved through the plugin id, so assembly-derived namespaces work),
then the core `metadata.<Key>` catalog, and finally derives a label from the key
itself (`FullName` becomes "Full name"). Only the display label is derived; stored
property keys and captured values are never rewritten.

## Exception messages

Add exception messages under `exceptions`. Each namespace segment and the
exception type become a lower-snake-case YAML segment. For example, an entry
for `System.IO.FileNotFoundException` looks like this:

```yaml
exceptions:
  system:
    io:
      file_not_found_exception: "The requested file could not be found."
```

The desktop app and CLI use the concrete type at user-facing error boundaries.
Plugin commands check the owning plugin's catalog before checking the core
catalog. Bundled plugins that display errors themselves can use the same
lookup with their translation namespace. Each lookup uses the usual culture and English
fallbacks. A file-not-found template can use `{0}` when the exception supplies
a file name. If the file name is unavailable, the host skips templates that
require it and continues looking for a fallback. For other placeholders,
pass the values from typed exception properties at the display boundary.
Plugin menu failures without
a translation keep the generic error message. The host still reports the
original exception through the plugin diagnostics pipeline.

## Verification

`LocalizationTests` exercises regional and English fallback, culture change
notifications, late registration, replacement and removal isolation, missing
keys, SmartFormat plural and numeric output, on-demand per-language loading, and
graceful fallback when a catalog is broken or its provider throws. An Avalonia integration test binds an existing `TextBlock` and switches
English to Lithuanian, verifying live text updates. UI contract tests verify that
the translated views retain their expected bindings and controls.
