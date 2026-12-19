# Split

File > Split... cuts the entries of the currently open catalog into part catalogs at entry
boundaries. It works on any catalog the app can open — legacy text, the JSON/XML catalog formats
and the database — because it splits the entries of the open catalog, not the bytes of one file
format. Split is a standalone feature plugin in
[SkyCD.Plugin.Feature.Split](https://github.com/SkyCD/SkyCD.Plugin.Feature.Split) with the stable
plugin id `SkyCD.Plugin.Feature.Split` (the id is persisted in the plugin settings, so renames keep
it), and owns its menu entry, dialog and split service. The host no longer carries a Split command.

## Install and availability

Split is published to GitHub Packages and the SkyCD marketplace, and is installed, enabled and
removed through Options > Plugins like any other plugin. Discovery reads the plugin assembly alone:
there is no `plugin.json`. The plugin contributes the File > Split... entry through
`IMenuPluginCapability.GetMenuContributions` only while it is loaded, so a host without the plugin
shows no Split entry and no separator left behind for the empty menu group. The entry needs an open
catalog and a loaded format that can write the parts; while no loaded format can write, the host
keeps the entry disabled, exactly as it does for Save As. After a plugin refresh — for example after
disabling or removing the plugin in Options — the entry disappears; re-enabling it brings the entry
back.

## What the wizard asks

The welcome page shows the current catalog and its entry count. Set the limits on the next page,
then choose the destination and select **Split**. The progress page shows preparation and writing
activity. The results page reports generated files, missing planned files when the total is known,
and any errors below those counts inside the result area. It is the last step: Back and the forward
button stay visible but disabled so the layout does not shift, and **Close** dismisses the wizard.
Reopen File > Split... to change the options and try again.

The dialog collects the output folder (the source folder by default), the part file name pattern,
the maximum entries per part and an optional maximum part size as a secondary cap. The output format
can be any installed writer available under Save As. The pattern
defaults to `part #N` plus the chosen format's extension. `#N`
expands to the legacy `#1`, `#2` naming, so splitting to `.scd` reproduces the original SkyCD Split
output; `{n}`, `{total}` and `{source}` are also available. The pattern extension must belong to the
chosen format, and a pattern that expands to anything but a plain file name in the output folder is
rejected before a file is written. Max entries per part and max part size are independent, and a
part ends when either limit is reached; the size limit is measured against the bytes each part
serializes to, so a part file is never larger than the limit unless a single entry alone exceeds it.

## Writing the parts

Split gets the active catalog from `ICatalogCollection.Active` and queries its items through
`ICatalog.Items`, then gets its writer from `IFileFormatService.GetWriter`. It creates an isolated temporary catalog
with `ICatalogCollection.CreateTemporaryCatalog` for each part or trial. The writer queries that catalog directly to assess data loss,
measure size and encode the final staged files. Disposing the temporary catalog removes its working data. Each part includes catalog-scope data such as virtual collections, custom status
definitions, scan exclusions, AI exclusions and auxiliary account data. Formats that cannot preserve
this data show a single data-loss warning for the run. Save As
and Split also warn when entry property names differ in the source catalog but the save snapshot treats
them as the same name. An accepted write keeps the first original name and value if the selected format
stores properties. The collision warning is listed separately from any losses reported by the format. An
existing file with a target part name stops the split before anything is written. Parts are staged
beside their target name and published with a rename, and progress is reported per part in the
host-owned window. Cancelling, declining the data-loss confirmation, or a write failure removes
staged files. If publication stops after a part was moved to its final path, the wizard lists that
part and any temporary files it could not remove. The source catalog is opened for reading only.

## Layout

The plugin follows the standard plugin project layout: `SplitPlugin` and `AssemblyInfo.cs` at the
root, menus and dialog wiring in `SplitPlugin`, limits, pattern rules and the split planner in
`Parsing`, dialog options and the view model in `ViewModels`, the host-embedded form in `Views`,
dialog messages in `Localization`, and its own exception types in `Exceptions`.
