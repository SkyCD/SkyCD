# Issue #2603: Shared wizard window

## Problem

Every wizard hand-built its own chrome. `MissingDataWindow` assembled a brand column, a scrolling
body and a navigation bar with a step counter, and the Split wizard repeated the same layout around
its own step artwork. Page structure, button behaviour and progress presentation therefore drifted
apart, and each new wizard started from a copy of the previous one.

## Solution

`SkyCD.UI` exposes one wizard that owns the chrome and renders declared pages. `WizardView` is the
reusable control — embed it in any window or plugin surface — and `WizardWindow` is a ready-made
dialog around it:

```xml
<wizards:WizardWindow xmlns:wizards="clr-namespace:SkyCD.UI.Controls.Wizards;assembly=SkyCD.UI.Components"
                      Title="Sample wizard">
    <wizards:WizardPage Step="intro" Image="/Assets/Wizard/Welcome.png">
        <wizards:WizardPage.Header>
            <TextBlock Classes="h1" Text="Hello!" />
        </wizards:WizardPage.Header>
        <wizards:WizardPage.Content>
            <TextBlock Text="How are you?" />
        </wizards:WizardPage.Content>
    </wizards:WizardPage>
    <wizards:WizardPage Step="fill" NextStep="summary" NextButtonText="Fill">
        <wizards:WizardPage.ImageOverlay>
            <!-- drawn on top of the left artwork -->
        </wizards:WizardPage.ImageOverlay>
        <wizards:WizardPage.Content>
            <!-- any controls -->
        </wizards:WizardPage.Content>
    </wizards:WizardPage>
    <wizards:WizardProgressPage Step="summary" Title="Working" />
</wizards:WizardWindow>
```

`Pages` is the markup content property of both types, so pages are written as direct children.
`WizardWindow` forwards `Pages`, `CurrentPage`, `CurrentStep`, `GoToStep`, `GoToPage`, `FindPage`
and the events to its `Wizard` view. It deliberately carries no markup of its own, so a derived
window can declare its pages in XAML without hiding a generated initializer.

### Layout

| Region | Source |
| --- | --- |
| Left panel | `WizardPage.Image`, stretched to fill, with `WizardPage.ImageOverlay` above it |
| Right panel | `WizardPage.Header` above `WizardPage.Content`, inside a vertical `ScrollViewer` |
| Navigation bar | Back, Next and Cancel, right-aligned below both panels |

The left panel collapses to zero width for a page that declares neither `Image` nor `ImageOverlay`,
so text-only wizards keep the full width. Its width comes from the `SkyWizardArtWidth` token and can
be overridden per window by redefining that key in the window resources.

### Navigation

- `Step` identifies a page; it defaults to the 1-based position of the page in `Pages`.
- `NextStep` names the page Next moves to. It defaults to the following page, and to closing the
  hosting window on the last page. It is an ordinary styled property, so a view model can reroute
  the flow at runtime. An unknown step throws `WizardStepNotFoundException`.
- Back replays the steps the user actually visited, which keeps branching flows predictable.
- `GoToStep` and `GoToPage` jump programmatically without raising `Navigating`.
- `Navigating` fires before a user move and can cancel it or replace `TargetPage`, which is where
  validation and branching decisions belong.
- `PageChanged` fires after the new page is shown. `CurrentPage` and `CurrentStep` report state.

### Buttons

`NextButtonText` and `BackButtonText` rename the buttons for one step, so the step that starts work
can read "Split" instead of "Next". `ShowNextButton` and `ShowBackButton` hide them, and the Cancel
button reads Close on the step that ends the flow. Cancel, and Next on the last page, close the
hosting window unless its `Closing` event refuses. The localized defaults come from the existing
`core.dialog.wizard.back`, `core.dialog.wizard.next`, `core.common.cancel` and `core.common.close`
keys, so no new translations were added.

### Progress page

`WizardProgressPage` is a ready-made step with an `h1` title, a polite status line and a progress
bar. `Value`, `Minimum`, `Maximum` and `IsIndeterminate` drive the bar, and both navigation buttons
stay hidden so the caller decides when the work may be left. Drive it from the `PageChanged` event
or from `GoToStep`, and re-enable Next when the work finishes.

Because the wizard hosts the page content in its own tree, the page pushes its property values into
its named controls instead of relying on bindings that walk up for the page as an ancestor.

## Focus

Moving to a page focuses its first focusable control, which keeps keyboard and screen-reader users
on the new content instead of on the button they just pressed.

## Tests

`tests/SkyCD.UI.Tests/WizardViewTests.cs` covers the art, overlay, header and content slots, the
collapsed left panel, forward and backward navigation, `NextStep` retargeting, the missing-step
exception, cancellation and redirection, per-step button titles, the progress page, closing the
hosting window from Cancel and Next on the last page, and a wizard declared entirely in XAML
(`tests/SkyCD.UI.Tests/Fixtures/SampleWizardWindow.axaml`, a derived `WizardWindow`).
