# Visual and accessibility QA

[Issue #2087](https://github.com/SkyCD/SkyCD/issues/2087) tracks the remaining desktop checks.

## Windows headless pass

The Release solution build succeeded at `bf0081d4d` on Windows 11 build 26300 with .NET SDK 10.0.404. All 416 tests in `SkyCD.UI.Tests` passed. The fixtures instantiate Avalonia views with synthetic data.

| Area | Verified by the headless suite | Desktop checks still open |
| --- | --- | --- |
| Theme and contrast | Advanced Find verifies that the name, path, type and status use the same foreground within each selected and unselected row in both themes. | Compare core and plugin dialogs in both themes, including button order, contrast, status and empty states. |
| Layout | Add To List checks the source-switch layout. Properties, Find and Options have targeted layout checks. | Compare File Picker, Add To List, Properties, Find, Options, Split, Loans, Locations and GenDesc at common window sizes and high display scaling. |
| Keyboard | Escape closes the About modal. Locations moves focus into a newly added inline editor. Advanced Find has result navigation coverage. | Exercise Tab and Shift+Tab order, visible focus, Enter and Escape, default actions and focus restoration across nested dialogs. |
| Automation | Tests check localized search and folder field names, folder validation, Options list rows and visibility checkboxes, and catalog tree and list rows. | Check reading order, icon-only controls, reorder actions and validation or progress announcements with a screen reader. |
| Localization | Switching Options to Lithuanian updates bound text and cancelling restores English. Layout regressions for Lithuanian labels have targeted coverage. | Check long names and supported translations for clipping, mixed language and mismatched placeholders across core and plugin dialogs. |
| Packaging | The suite opens both GenDesc dialogs in their host window and checks cancellation while Split is busy. | Run supported package variants on each supported desktop OS and compare layout, native pickers and window placement. |

Reproduce the headless pass after restoring dependencies.

```powershell
dotnet build SkyCD.slnx --configuration Release --no-restore
dotnet test tests/SkyCD.UI.Tests/SkyCD.UI.Tests.csproj --configuration Release --no-build
```

## Native Windows keyboard and automation spot check

The Release build at `62ce48746` ran on Windows 11 build 26300 with an isolated database and the seeded Library, Movies, Music and Projects folders. In the dark desktop theme, Windows UI Automation exposed named tree items and selectable details rows for the fixture folders. The Find toolbar button opened Quick Find and moved focus into the field announced as “Filter by name or catalog path.” Pressing Escape closed Quick Find and restored focus to the selected Movies row. This pass covered the main window and Quick Find. The dialog matrix and assistive-technology checks are still open.

## Native Windows Add To List automation spot check

The Release build at `acd5302a` ran on Windows 11 build 26300 in the dark theme with a fresh QA database and the seeded Library destination. Edit > Add opened the From Folder page. Windows UI Automation exposed names for the media name field, folder path, icon-only Browse for folder button, Add folders and Add files checkboxes, and OK and Cancel. OK was disabled for the blank fixture, and clicking Cancel closed the dialog. The automation tool listed only the owner as a keyboard target and shifted focus to the owner when sending keys. Tab order, default Enter, Escape and focus restoration therefore remain unverified for this modal.

## English and Lithuanian resource comparison

The Windows 11 build 26300 Release checkout at `c68886bb` has 1,047 matching English and Lithuanian keys across the six core YAML catalogs. The audit parsed the YAML with YamlDotNet and compared each translation's numeric format argument indices. The same key and index comparison covered 169 entries in the in-tree Split, Loans, Locations and GenDesc catalogs. No missing or blank Lithuanian values, extra keys or differing numeric argument indices were found in those catalogs.

All 40 selected headless UI tests passed, including live language switching, Advanced Find field names and saved-search placeholder layout, the Options MCP status label, and Add To List labels and validation. This verifies the resource structure and those specific controls. The desktop review for long strings, mixed-language text and clipping across the full dialog matrix remains open.

## Release package verification

The publish script completed for all three configured framework-dependent Release targets at `6b2023ab` on Windows 11 build 26300 with .NET SDK 10.0.404. The app launchers had PE, ELF and Mach-O headers for `win-x64`, `linux-x64` and `osx-x64` respectively, and each dependency manifest declared the matching runtime target. Each output included Loans, Locations, FTP, SMB and WebDAV. The Windows package opened natively with an isolated profile, and UI Automation exposed the seeded Library tree and Movies details row. This verifies package creation and Windows startup. Native picker behavior and window placement across packages, and Linux and macOS desktop execution, remain open.

## Windows native folder picker cancellation

The `win-x64` framework-dependent Release package at `6b2023ab` ran on Windows 11 build 26300 with an isolated profile. On Add To List > From Folder, Browse opened a native Select Folder dialog. Clicking its Cancel button returned to Add To List, left the folder path empty and restored focus to Browse for folder in Windows UI Automation. The picker was accessible as a child of the app, but the automation tool could not set its folder field, so accepting a selection and keyboard-only picker navigation remain open.

## Native Windows Options reorder spot check

The `win-x64` Release package at `6b2023ab` ran on Windows 11 build 26300 in the dark theme with a fresh QA profile. In Options > Details columns, Windows UI Automation exposed named Name, Size, Type and Status rows and named Move up and Move down buttons. Moving Name down kept it selected and enabled Move up. In Options > Toolbar, UI Automation exposed command and Separator names along with Add separator and both move actions. Moving New down kept it selected. Cancelling Options returned to the main window with Name still the first column and New still the first toolbar action. Screen-reader announcements and keyboard-only reordering remain open.

## Native Windows Advanced Find result names

The `win-x64` Release package at `6b2023ab` ran on Windows 11 build 26300 in the dark theme with the seeded catalog. Advanced Find showed instructions before searching and disabled Open. An unfiltered search returned ten entries and enabled Open. The saved-search name field exposed its label. Result rows exposed a raw `CatalogFindResult` record string as their UI Automation name, including implementation fields. This change binds the selectable row's accessible name to its catalog path so results with the same filename in different folders can be distinguished. With the fix built in Release, native UI Automation returned `Library / Movies / Arrival.mkv` and `Library / Movies / Interstellar.mkv` as selectable row names. The headless regression checks the actual row peer in both themes. Screen-reader announcements remain open.

## Validation and progress automation peers

The Release build on Windows 11 build 26300 passed all 11 targeted Add To List folder accessibility and Adding Progress layout tests. The synthetic folder fixture verified that the required-path error is exposed on both the field and the polite live-region peer in English and Lithuanian. The synthetic scan verified that the progress bar is named and that the live-region peer exposes the updated stage and severity summary after a warning and an error. This checks the text available to assistive technology. Native live-region event delivery and spoken announcements remain open.

## Advanced Find window size and scaling

The Windows 11 build 26300 Release checkout passed all seven targeted saved-search tests. An isolated saved-search repository exercised English and Lithuanian at the default 760 × 580 window size and at the 640 × 440 minimum. The Avalonia headless platform applied 100% render scaling to the default window and 150% and 200% to the minimum window. The saved-search placeholder fit, and Save, Load, Update, Open and Close all remained within the client area in all six layout cases. Physical monitor scaling and the other dialogs remain open.

## Add To List and GenDesc render scaling

The Windows 11 build 26300 Release checkout passed all 40 targeted Add To List and GenDesc UI tests. At simulated 100%, 150% and 200% render scaling, Add To List kept its English and Lithuanian source labels inside the buttons and all five fixture source buttons within the dialog. The packaged GenDesc Description (640 × 520) and NFO Save (520 × 240) views were loaded through the plugin assembly context with their translation catalog registered. At all three scales their visible buttons stayed inside the host client area and Close dismissed each modal. These checks cover fixed-size headless fixtures. Native scaling and real description or NFO content remain open.

## Properties, Options and Locations render scaling

The Windows 11 build 26300 Release checkout passed all 32 targeted tests for these views. At simulated 100%, 150% and 200% render scaling, Properties (411 × 560) retained the stored description and kept OK and Cancel inside the client area. The Options MCP status-icon label fit in English and Lithuanian, and its checkbox and URL field remained aligned, including at the 700 × 460 minimum at 150% and 200%. In a 600 × 300 Locations fixture with 30 existing rows, Add focused the new inline editor and accepted keyboard text at each scale. These results cover the named controls in headless fixtures. Native scaling and equivalent coverage for other pages remain open.

## Loans Contacts accessibility and scaling

The Windows 11 build 26300 Release checkout passed five targeted UI tests and all 55 Loans plugin tests. At simulated 100%, 150% and 200% in a 430 × 440 headless host, the contributed Contacts page exposed its long Unicode contact name on the selectable row and named all 11 editor fields. The Lent Items tab showed its localized empty state. Contact rows now use ellipsis when display text exceeds the column width, and their automation name retains the full contact name. Native screen-reader behavior and Loans dialog coverage remain open.

## Loans editor empty state and history

The Windows 11 build 26300 Release checkout passed all seven targeted contributed-page UI tests. A 411 × 460 headless Loan Editor fixture used an isolated catalog entry and borrower at light/100% and dark/200%. Before lending, the localized empty-history message was visible and Mark Returned was disabled. Lending through the editor populated history, removed the empty state and enabled Mark Returned for the selected active loan. The note field now has a localized accessible name, and the selectable history row exposes the same borrower and status summary as its displayed text. Native screen-reader announcements remain open.

## Modal Enter, Escape and focus restoration

The Windows 11 build 26300 Release checkout passed all 44 targeted dialog, Add To List and Advanced Find tests. The headless tests sent keyboard input to the actual hosted windows. In Advanced Find, Enter on a focused result opened that result, while Escape dismissed the modal. Add To List now declares OK as its default action and Cancel as its Escape action. Enter accepted a valid title and left the empty-title modal open. Escape dismissed the invalid draft. Both dialogs restored focus to the previously focused owner field after closing. Native modal keyboard testing and tab-order coverage remain open.

## Add To List folder tab order

The Windows 11 build 26300 Release checkout passed all three targeted folder accessibility tests. In the headless From Folder form, Tab moved from the media name to the folder path and then to Browse, which entered the keyboard focus-visible state. Shift+Tab traversed the same controls in reverse. This verifies the actual dialog controls and Avalonia focus state. Native focus-ring appearance and the remaining dialogs' tab order remain open.

## Rendered light and dark comparison

At `7f4fb1a5`, Avalonia's headless Skia renderer captured four Release fixtures on Windows 11 build 26300. Temporary capture instrumentation was removed after the four selected tests passed.

- Advanced Find used two synthetic results at 760 × 580 and 100% in both themes. The selected row had a distinct background, and its name, path, type and status remained readable. Search preceded Cancel, and Open preceded Close in both themes. The fixture supplied result rows directly and had no navigation callback, so Open was disabled. [Light](../screenshots/2087-find-light.png) · [Dark](../screenshots/2087-find-dark.png)
- Loan Editor used an unselected synthetic borrower and empty loan history at 411 × 460, with 100% light and 200% dark rendering. The empty message and disabled Mark Returned control were visible in both captures. The optional note and due-date placeholders were visually faint in both themes. Their native contrast remains unverified. [Light](../screenshots/2087-loans-light.png) · [Dark](../screenshots/2087-loans-dark.png)

Native desktop capture was unavailable during this pass. These captures cover the fixture client areas and leave native chrome, monitor scaling and the complete theme comparison open.

The Loans follow-up moved the note label and localized date-format hint into persistent text. The date fields expose the hint as automation help text. The same light/100% and dark/200% fixtures were rendered again and inspected. Both labels, the action buttons and the empty-history message fit in the client area. [Updated light](../screenshots/2087-loans-labels-light.png) · [Updated dark](../screenshots/2087-loans-labels-dark.png)

## Native Windows Properties after updating main

The Release QA tree at `3704d54d` includes main at `828b2b0a`. On Windows 11 build 26300, an isolated profile opened Properties for the seeded Movies folder from the details-list context menu. The native dark dialog placed OK before Cancel and displayed clear unselected rating outlines. Windows UI Automation exposed Rating as a slider with the current description “Not rated.” The formatting toolbar exposed descriptions for the Bold, Italic and Underline controls. Clicking Cancel closed the dialog. [Native dark Properties](../screenshots/2087-properties-native-dark.jpg)

A diagnostic Release build from `8cad5d44` forced the app's Light theme and used a separate profile with the same seeded folder. At the default dialog size, the light dialog showed clear unselected rating outlines on a light background, preserved OK before Cancel, and exposed the same rating description through UI Automation. The dialog showed no visible clipping in this fixture. Native keyboard navigation, screen-reader use, and display scaling remain open. [Native light Properties](../screenshots/2087-properties-native-light.jpg)

The five unselected stars had approximate outline-to-background contrast ratios of 21.0:1 in the light capture and 11.7:1 to 11.9:1 in the dark capture. For each star, the measurement used the median luminance of the 12 pixels with the largest luminance difference from the neighboring background. The JPEG samples cover solid outline pixels in this fixture. Edge pixels, selected states and other controls still need separate measurements.

In the same light build, native Tab traversal moved through File, New, Find, the Library tree item, the splitter thumb, and the Movies details row before returning to File. Shift+Tab traversed those controls in reverse. Shift+F10 from Library opened its context menu, which exposed Properties in UI Automation, and Escape returned focus to Library.

With the Movies details row focused, Shift+F10 opened its context menu and End followed by Enter opened Properties. UI Automation reported the dialog as focused and exposed the Rating slider as “Not rated.” Sending Windows keyboard input directly to the foreground modal verified forward and reverse traversal among General, Name and Rating, and Escape closed Properties and restored focus to Movies. Further Tab presses reached the comments editor, where both Tab and Ctrl+Tab left focus in the editor. The fix lets Tab leave the editor. A headless regression test verified that pressing Tab from Comments focuses OK on the actual Properties window.

The patched Windows Release build at `2560f22f` used the system theme and a disposable copy of the Movies catalog. Tab moved from Comments to OK and then Cancel. Shift+Tab moved back to OK, and Enter closed the dialog and restored focus to Movies. Enter from the Name field also took the default action and restored focus to Movies. When Rating held focus, Enter exercised the rating control's own action and Escape dismissed the dialog and restored focus to Movies.

The Windows Release build at `9114dd79` exposed both editable fields by name in native UI Automation. The Name field reported “Name:” with the value “Movies,” and the editable Comments field reported “Comments:”. Screen-reader speech remains open.

## Native Windows Add To List at 100% scale

The Windows Release build at `ba211f9a` used the system theme and an isolated seeded catalog on a 1920 × 1080 display. Windows reported 96 DPI (100% scale) for both the main window and Add To List. In the default From Folder view, Tab moved through From Folder, From Internet, Title only, Media name, Folder path, and the named Browse for folder button. Shift+Tab moved from Browse back to Folder path. Escape closed the blank dialog and returned focus to the main window. The native high-scaling matrix remains open.

The Windows Release build at `9114dd79` also accepted a folder through the nested native picker. Ctrl+L focused the address field. Enter navigated to the empty synthetic folder, and Tab reached Select Folder. Space accepted the selection. Add To List resumed, displayed the selected folder in Folder path, and restored focus to Browse for folder.

## Linux startup under WSLg

The self-contained `linux-x64` Release package from `40fcede8` started on Ubuntu 24.04.5 LTS under WSLg with an isolated catalog. The minimal Ubuntu environment lacked `libICE.so.6`. The app opened its SkyCD window after loading Ubuntu's `libice6` and `libsm6` from the temporary QA directory.

X11 reported a 1280 × 800 main window at (54, 96) on screen 0. The light-theme capture shows the menu, toolbar, catalog tree, details list, and status bar within the client area. The status shows the deletion of a synthetic Movies row during menu testing. Linux process file handles confirmed that the app used the disposable database. Open Catalog was disabled because the package had no readable catalog format plugin. [Linux main window under WSLg](../screenshots/2087-linux-wslg-startup.png)

Adding the first-party JSON format plugin to the temporary deployment enabled Open Catalog. Clicking it opened the Linux picker at 1096 × 822 and (178, 117) on X11 screen 0. The picker received focus, and Escape closed it and returned focus to SkyCD. On a second pass, Ctrl+L exposed the location field. Enter left the picker open with the fixture path in the field. Clicking Open closed the picker, returned focus to SkyCD, and changed the window title to `SkyCD - qa-picker-catalog.json`, confirming that the app opened the selected synthetic JSON fixture. Picker behavior on other Linux desktops remains open.

## Earlier desktop and package evidence

The earlier partial passes cover [Windows dark-theme findings](https://github.com/SkyCD/SkyCD/issues/1794#issuecomment-7329819618), [Lithuanian layout findings](https://github.com/SkyCD/SkyCD/issues/1794#issuecomment-7328283584) and [cross-publish results](https://github.com/SkyCD/SkyCD/issues/1794#issuecomment-7329270015). These were recorded against older commits. The Windows visual findings reference locally retained screenshots. The cross-publish verified binaries for Windows, Linux and macOS from a Windows host. Native Linux and macOS validation is still open.

For each remaining desktop pass, record the commit, OS, package variant, theme, display scaling, window size, language, fixture and outcome. Attach screenshots for visual findings using synthetic catalog data.

## Linux Orca and the AT-SPI application root

[SkyCD #2178](https://github.com/SkyCD/SkyCD/issues/2178) tracks the X11 screen-reader failure first observed in Split. With Avalonia 12.1.6, the AT-SPI registry lists `Avalonia Application`, but its `org.a11y.atspi.Accessible.Parent` returns the null object reference. Orca 51 then rejects the application as outside the accessible desktop and fails to establish an active Split window. The same failure affects other Avalonia applications in a regular GNOME session. Avalonia 12.2.1 still returns the null reference. [Avalonia #22697](https://github.com/AvaloniaUI/Avalonia/issues/22697) · [12.2.1 application handler](https://github.com/AvaloniaUI/Avalonia/blob/12.2.1/src/Avalonia.FreeDesktop.AtSpi/ApplicationAccessibleHandler.cs)

The Release build at `b5625eb6` reproduced the null parent in a regular Xubuntu X11 session on Ubuntu 26.10. On the same accessibility bus, Thunar reported the registry desktop root as its parent. This run queried the registry and application over D-Bus. Orca and audible output were not exercised in this session.

When testing an Avalonia release that fixes the application parent, use a regular Linux desktop session with working audio and run SkyCD through X11 or XWayland. Native Wayland registration is tracked separately. [Avalonia #22696](https://github.com/AvaloniaUI/Avalonia/issues/22696)

1. Start Orca with `orca --debug-file=orca-skycd.log`. Confirm that it announces controls in a GTK application in the same session.
2. Launch SkyCD. In Accerciser or through AT-SPI, confirm that SkyCD appears under the registry desktop and that its application parent resolves to the registry desktop root at `/org/a11y/atspi/accessible/root`.
3. Navigate the main window by keyboard, then open Split on a test catalog. Tab and Shift+Tab through the dialog. Confirm that Orca follows focus and announces each focused control's name and role, including the selected split limit and its current value where applicable.
4. Close Split with Escape and confirm that Orca follows focus back to the main window. Record the desktop session type, Avalonia and Orca versions, observed announcements and any application or window rejection in the Orca log.

The application-parent check verifies AT-SPI registration. Audible announcements and keyboard navigation require the Orca pass.
