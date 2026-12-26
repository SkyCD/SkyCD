using SkyCD.Core.Plugins.Runtime.FileFormats.Exceptions;
using SkyCD.Core.Catalog.Exceptions;
using SkyCD.Presentation.Localization;
using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.Views;
using SkyCD.Plugin.Runtime.Exceptions;
using SkyCD.Presentation.Catalog;
using SkyCD.UI.Dialogs;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class QuestionDialogTests
{
    [AvaloniaFact]
    public async Task MenuTimeoutSuspendsForAnOwnedModalOrVisibleProgress()
    {
        var owner = new Window();
        var tool = new Window();
        var modal = new QuestionDialog("Confirm", "Continue?");
        owner.Show();
        try
        {
            tool.Show(owner);
            Assert.False(MainWindow.ShouldSuspendPluginMenuTimeout(owner, isProgressVisible: false));
            Assert.True(MainWindow.ShouldSuspendPluginMenuTimeout(owner, isProgressVisible: true));

            var completion = modal.ShowDialog<QuestionResult>(owner);
            Assert.True(MainWindow.ShouldSuspendPluginMenuTimeout(owner, isProgressVisible: false));

            modal.Close(QuestionResult.No);
            await completion;
            Assert.False(MainWindow.ShouldSuspendPluginMenuTimeout(owner, isProgressVisible: false));
            Assert.True(MainWindow.ShouldSuspendPluginMenuTimeout(owner, isProgressVisible: true));
        }
        finally
        {
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task ModalQuestionBlocksAllOtherWindowsAndRestoresTheirPriorState()
    {
        var main = new Window();
        var secondary = new Window { IsEnabled = false };
        var late = new Window();
        var outer = new QuestionDialog("First", "Continue?");
        var inner = new QuestionDialog("Second", "Continue?");
        main.Show();
        secondary.Show();
        try
        {
            var outerDecision = outer.ShowModalAsync();
            Assert.True(outer.IsEnabled);
            Assert.False(main.IsEnabled);
            Assert.False(secondary.IsEnabled);

            late.Show();
            Assert.False(late.IsEnabled);
            Assert.True(MainWindow.ShouldSuspendPluginMenuTimeout(late, isProgressVisible: false));

            var innerDecision = inner.ShowModalAsync();
            Assert.False(outer.IsEnabled);
            Assert.True(inner.IsEnabled);
            inner.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal(QuestionResult.No, await innerDecision.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(outer.IsEnabled);
            Assert.False(main.IsEnabled);
            Assert.False(late.IsEnabled);

            outer.Close();
            Assert.Equal(QuestionResult.Cancel, await outerDecision.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(main.IsEnabled);
            Assert.True(late.IsEnabled);
            Assert.False(secondary.IsEnabled);
        }
        finally
        {
            inner.Close();
            outer.Close();
            late.Close();
            secondary.Close();
            main.Close();
        }
    }

    [AvaloniaFact]
    public async Task ModalQuestionCanOpenBeforeAnyOtherWindow()
    {
        var dialog = new QuestionDialog("Startup", "Continue?", QuestionButtons.Ok);
        var decision = dialog.ShowModalAsync();
        try
        {
            Assert.Null(dialog.Owner);
            Assert.True(dialog.IsVisible);
            var button = Assert.Single(dialog.FindControl<UniformGrid>("Actions")!.Children.OfType<Button>());
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(QuestionResult.Ok, await decision.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("↩️", true, "en", "This catalog has unsaved changes. Save before closing?")]
    [InlineData(null, false, "lt", "Šiame kataloge yra neįrašytų pakeitimų. Ar norite juos įrašyti prieš užverdami katalogą?")]
    [InlineData("no emoji artwork", false, "en", "Close the catalog?")]
    public async Task MessageIconUsesTwemojiAndLeavesRoomForWrappedText(string? emoji, bool showIcon, string language, string message)
    {
        var owner = new Window();
        owner.Show();
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo(language));
            var showing = emoji is null
                ? QuestionDialog.AskAsync("Catalog", message, icon: QuestionIcon.None)
                : QuestionDialog.AskAsync("Catalog", message, icon: emoji);
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.IsType<QuestionDialog>(Assert.Single(owner.OwnedWindows));

            var icon = dialog.FindControl<Image>("MessageIcon")!;
            var text = dialog.FindControl<TextBlock>("QuestionText")!;
            Assert.Equal(showIcon, icon.IsVisible);
            if (showIcon)
            {
                Assert.NotNull(icon.Source);
                Assert.Equal(32, icon.Bounds.Width);
                Assert.True(text.Bounds.Left >= icon.Bounds.Right);
            }

            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal(QuestionResult.No, await showing.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            owner.Close();
            localization.SetCulture(previousCulture);
        }
    }

    [AvaloniaFact]
    public void PresetMessageIconsAllResolveToDistinctArtwork()
    {
        QuestionIcon[] presets = [QuestionIcon.Information, QuestionIcon.Question, QuestionIcon.Warning, QuestionIcon.Error];

        var sources = presets.Select(preset =>
            new QuestionDialog("Title", "Message", QuestionButtons.Ok, icon: preset).FindControl<Image>("MessageIcon")!.Source).ToArray();

        Assert.All(sources, source => Assert.NotNull(source));
        Assert.Equal(presets.Length, sources.Distinct().Count());
    }

    [AvaloniaTheory]
    [InlineData("en", "Could not open the selected catalog.", false, "Line 3: Invalid JSON record.")]
    [InlineData("lt", "Nepavyko atverti pasirinkto katalogo.", false, "Eilutė 3: Netinkamas JSON įrašas.")]
    [InlineData("en", "Could not open the selected catalog.", true, "The catalog contains more than one entry with ID ‘duplicate’.")]
    [InlineData("lt", "Nepavyko atverti pasirinkto katalogo.", true, "Kataloge yra keli įrašai, kurių identifikatorius „duplicate“.")]
    public async Task CatalogReadErrorShowsTheFullFileNameAndScrollableDiagnostic(
        string culture, string summary, bool duplicateEntry, string parserDetail)
    {
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        var owner = new Window();
        owner.Show();
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo(culture));
            var path = "/catalogs/" + string.Join('/', Enumerable.Repeat(new string('m', 92), 15)) + "/invalid.ascd";
            Exception error = duplicateEntry
                ? new DuplicateCatalogEntryIdException("duplicate")
                : new FileFormatReadFailedException(parserDetail);
            var (title, question, diagnostic) = MainWindow.BuildCatalogOpenErrorMessage(path, error);
            var dialog = new QuestionDialog(title, question, QuestionButtons.Ok, diagnostic);
            var showing = dialog.ShowDialog<QuestionResult>(owner);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(summary, dialog.FindControl<TextBlock>("QuestionText")!.Text);
            var details = dialog.FindControl<ItemsControl>("DetailsList")!;
            Assert.Equal([path, parserDetail], details.Items.Cast<string>());
            var scroll = details.FindAncestorOfType<ScrollViewer>()!;
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            var ok = Assert.Single(dialog.FindControl<UniformGrid>("Actions")!.Children.OfType<Button>());
            Assert.True(ok.Focus());
            dialog.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            dialog.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(scroll, dialog.FocusManager?.GetFocusedElement());
            dialog.KeyPressQwerty(PhysicalKey.PageDown, RawInputModifiers.None);
            dialog.KeyReleaseQwerty(PhysicalKey.PageDown, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(scroll.Offset.Y > 0);

            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal(QuestionResult.Cancel, await showing.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            owner.Close();
            localization.SetCulture(previousCulture);
        }
    }

    [AvaloniaTheory]
    [InlineData(QuestionButtons.Ok, 0, -1, QuestionResult.Ok)]
    [InlineData(QuestionButtons.OkCancel, 0, 1, QuestionResult.Ok, QuestionResult.Cancel)]
    [InlineData(QuestionButtons.YesNo, 0, 1, QuestionResult.Yes, QuestionResult.No)]
    [InlineData(QuestionButtons.YesNoCancel, 0, 2, QuestionResult.Yes, QuestionResult.No, QuestionResult.Cancel)]
    [InlineData(QuestionButtons.SaveDiscardCancel, 0, 2, QuestionResult.Save, QuestionResult.Discard, QuestionResult.Cancel)]
    [InlineData(QuestionButtons.SaveAnywayCancel, 1, 1, QuestionResult.Save, QuestionResult.Cancel)]
    public async Task ButtonsHaveExpectedOrderWidthRolesAndResults(
        QuestionButtons set, int defaultIndex, int cancelIndex, params QuestionResult[] expected)
    {
        var owner = new Window();
        owner.Show();
        try
        {
            for (var index = 0; index < expected.Length; index++)
            {
                var dialog = new QuestionDialog("Title", "Question?", set);
                var decision = dialog.ShowDialog<QuestionResult>(owner);
                Dispatcher.UIThread.RunJobs();

                var buttons = dialog.FindControl<UniformGrid>("Actions")!.Children.Cast<Button>().ToArray();
                Assert.Equal(expected.Length, buttons.Length);
                Assert.Equal(defaultIndex, System.Array.FindIndex(buttons, button => button.IsDefault));
                Assert.Equal(cancelIndex, System.Array.FindIndex(buttons, button => button.IsCancel));
                Assert.All(buttons, button =>
                {
                    Assert.Equal(110, button.MinWidth);
                    Assert.Equal(buttons[0].Bounds.Width, button.Bounds.Width);
                });

                buttons[index].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(expected[index], await decision);
            }
        }
        finally
        {
            owner.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(QuestionButtons.YesNoCancel, PhysicalKey.Enter, QuestionResult.Yes)]
    [InlineData(QuestionButtons.YesNoCancel, PhysicalKey.Escape, QuestionResult.Cancel)]
    [InlineData(QuestionButtons.YesNo, PhysicalKey.Escape, QuestionResult.No)]
    [InlineData(QuestionButtons.Ok, PhysicalKey.Escape, QuestionResult.Cancel)]
    [InlineData(QuestionButtons.SaveAnywayCancel, PhysicalKey.Enter, QuestionResult.Cancel)]
    public async Task KeyboardUsesDialogRolesEvenWhenAnotherActionHasFocus(
        QuestionButtons set, PhysicalKey key, QuestionResult expected)
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var dialog = new QuestionDialog("Title", "Question?", set);
            var decision = dialog.ShowDialog<QuestionResult>(owner);
            Dispatcher.UIThread.RunJobs();
            var buttons = dialog.FindControl<UniformGrid>("Actions")!.Children.Cast<Button>();
            (buttons.FirstOrDefault(button => !button.IsDefault) ?? buttons.First()).Focus();
            dialog.KeyPressQwerty(key, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(decision.IsCompleted);
            Assert.Equal(expected, await decision);
        }
        finally
        {
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task CustomInstallActionUsesCancelAsTheKeyboardDefault()
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var dialog = new QuestionDialog("Plugins", "Install Example?", QuestionButtons.OkCancel, actionLabel: "Install");
            var decision = dialog.ShowDialog<QuestionResult?>(owner);
            Dispatcher.UIThread.RunJobs();

            var buttons = dialog.FindControl<UniformGrid>("Actions")!.Children.Cast<Button>().ToArray();
            Assert.Equal("Install", buttons[0].Content);
            Assert.False(buttons[0].IsDefault);
            Assert.True(buttons[1].IsDefault);
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(decision.IsCompleted);
            Assert.Equal(QuestionResult.Cancel, await decision);

            var dismissed = new QuestionDialog("Plugins", "Install Example?", QuestionButtons.OkCancel, actionLabel: "Install");
            var dismissal = dismissed.ShowDialog<QuestionResult?>(owner);
            dismissed.Close();
            Assert.Null(await dismissal);
        }
        finally
        {
            owner.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HiddenQuestionDetailsStayOutOfKeyboardNavigation(bool includeEmptyDetails)
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var dialog = new QuestionDialog("Confirm", "Continue?", QuestionButtons.OkCancel,
                includeEmptyDetails ? Array.Empty<string>() : null);
            var decision = dialog.ShowDialog<QuestionResult>(owner);
            Dispatcher.UIThread.RunJobs();

            var details = dialog.FindControl<ScrollViewer>("QuestionDetails")!;
            Assert.False(details.IsEffectivelyVisible);
            Assert.False(details.Focus());
            var buttons = dialog.FindControl<UniformGrid>("Actions")!.Children.OfType<Button>().ToArray();
            Assert.True(buttons[0].Focus());

            PressTab();
            Assert.Same(buttons[1], dialog.FocusManager?.GetFocusedElement());
            PressTab();
            Assert.Same(buttons[0], dialog.FocusManager?.GetFocusedElement());

            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal(QuestionResult.Cancel, await decision.WaitAsync(TimeSpan.FromSeconds(5)));

            void PressTab()
            {
                dialog.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                dialog.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void ShowsDetailsOnlyWhenProvided()
    {
        var plain = new QuestionDialog("Title", "Question?");
        Assert.False(plain.FindControl<Border>("DetailsBorder")!.IsVisible);

        string[] details = ["First loss", "Second loss"];
        var warning = new QuestionDialog("Title", "Question?", details: details);
        Assert.True(warning.FindControl<Border>("DetailsBorder")!.IsVisible);
        Assert.Equal(details, warning.FindControl<ItemsControl>("DetailsList")!.Items.Cast<string>());
    }

    [Theory]
    [InlineData("en", "catalog", "collection")]
    [InlineData("lt", "katalogas", "rinkinys")]
    public void UnsavedChangesWordingIdentifiesWhatWillBeSaved(string language, string catalog, string collection)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
        Assert.Contains(catalog, LocalizationService.Current.Get(AppUiKeys.SaveCatalogConfirmation, culture));
        Assert.Contains(collection, LocalizationService.Current.Get(AppUiKeys.SaveCollectionConfirmation, culture));
    }
}
