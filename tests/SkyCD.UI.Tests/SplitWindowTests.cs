using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.App.PluginHost;
using SkyCD.Plugin.Feature.Split;
using SkyCD.Plugin.Feature.Split.Exceptions;
using SkyCD.Plugin.Feature.Split.Localization;
using SkyCD.Plugin.Feature.Split.Models;
using SkyCD.Plugin.Feature.Split.Parsing;
using SkyCD.Plugin.Feature.Split.ViewModels;
using SkyCD.Plugin.Feature.Split.Views;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.FileFormats;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.TestSupport;
using SkyCD.UI.Controls.Wizards;
using SkyCD.UI.Dialogs;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public sealed class SplitWindowTests
{
    [AvaloniaTheory]
    [InlineData("en", "Bytes")]
    [InlineData("lt", "Baitai")]
    public async Task SizeUnitMenuLocalizesBytesWithoutChangingTheByteLimit(string cultureName, string bytesLabel)
    {
        const string localizationNamespace = "plugins.SkyCD.Plugin.Feature.Split";
        using var workspace = new TestWorkspace();
        SplitRequest? captured = null;
        var viewModel = new SplitDialogViewModel("catalog", 12, workspace.Root,
            [new SplitFormatOption("json", "JSON", "json", [".json"])], "json",
            (request, _, _) =>
            {
                captured = request;
                return Task.FromResult(new SplitResult([], 0));
            })
        {
            PartSize = "37"
        };
        var editor = new SplitEditor { DataContext = viewModel };
        var window = new Window { Width = 480, Height = 340, Content = editor };
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        localization.Register(localizationNamespace, new SplitPlugin());
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo(cultureName));
            window.Show();
            var sizeUnitPicker = editor.FindControl<ComboBox>("SizeUnitPicker")!;
            sizeUnitPicker.IsDropDownOpen = true;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var labels = sizeUnitPicker.GetRealizedContainers().OfType<ComboBoxItem>()
                .Select(item => Assert.Single(item.GetVisualDescendants().OfType<TextBlock>()).Text);
            Assert.Equal([bytesLabel, "KB", "MB", "GB"], labels);

            sizeUnitPicker.SelectedIndex = 0;
            sizeUnitPicker.IsDropDownOpen = false;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Bytes", viewModel.PartSizeUnit);
            Assert.Contains(sizeUnitPicker.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == bytesLabel);
            viewModel.NextCommand.Execute(null);
            await viewModel.SplitCommand.ExecuteAsync(null);

            Assert.NotNull(captured);
            Assert.Equal(37L, captured.MaxPartSizeBytes);
        }
        finally
        {
            window.Close();
            localization.SetCulture(previousCulture);
            localization.Unregister(localizationNamespace);
        }
    }

    [AvaloniaTheory]
    [InlineData("en", 3, false)]
    [InlineData("lt", 3, false)]
    [InlineData("en", 0, true)]
    [InlineData("lt", 0, true)]
    [InlineData("en", 3, true)]
    [InlineData("lt", 3, true)]
    public void SplitWarningDistinguishesHierarchyChangesFromFormatLoss(
        string cultureName, int promotedCount, bool hasFormatLoss)
    {
        const string localizationNamespace = "plugins.SkyCD.Plugin.Feature.Split";
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        localization.Register(localizationNamespace, new SplitPlugin());
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo(cultureName));
            var formatName = hasFormatLoss ? "Example format" : "SkyCD JSON";
            FileFormatDataLossItem[] losses = hasFormatLoss
                ? [new(FileFormatDataLossCategories.Entries, FileFormatDataLossFields.Status, 7)]
                : [];
            var request = SplitPlugin.BuildDataLossQuestion(new SplitDataLossPreview(formatName, losses, promotedCount));
            var dialog = new QuestionDialog(request);

            Assert.Equal(QuestionButtons.SaveAnywayCancel, request.Buttons);
            Assert.Equal(cultureName == "lt" ? "Peržiūrėkite skaidymo pakeitimus" : "Review Split changes", dialog.Title);
            var text = dialog.FindControl<TextBlock>("QuestionText")!.Text!;
            var hierarchyExplanation = cultureName == "lt" ? "Atidarius dalį atskirai" : "opened independently";
            var formatExplanation = cultureName == "lt" ? "negali išsaugoti" : "cannot store";
            Assert.Equal(promotedCount > 0, text.Contains(hierarchyExplanation, StringComparison.Ordinal));
            Assert.Equal(hasFormatLoss, text.Contains(formatExplanation, StringComparison.Ordinal));
            if (promotedCount > 0)
            {
                Assert.Contains("3", text, StringComparison.Ordinal);
            }

            if (hasFormatLoss)
            {
                Assert.Contains(formatName, text, StringComparison.Ordinal);
                Assert.Contains("7", Assert.Single(request.Details!), StringComparison.Ordinal);
            }
            else
            {
                Assert.DoesNotContain(formatName, text, StringComparison.Ordinal);
                Assert.Empty(request.Details!);
            }
        }
        finally
        {
            localization.SetCulture(previousCulture);
            localization.Unregister(localizationNamespace);
        }
    }

    [AvaloniaTheory]
    [InlineData("en", "Details")]
    [InlineData("lt", "Išsami informacija")]
    public async Task SplitWarningDetailsCanBeReadWithTheKeyboardAndKeepCancelAsTheDefault(
        string cultureName, string detailsName)
    {
        const string localizationNamespace = "plugins.SkyCD.Plugin.Feature.Split";
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        localization.Register(localizationNamespace, new SplitPlugin());
        var owner = new Window();
        owner.Show();
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo(cultureName));
            var losses = Enumerable.Range(1, 25).Select(index => new FileFormatDataLossItem(
                FileFormatDataLossCategories.Entries, $"Metadata field {index}", index)).ToArray();
            var request = SplitPlugin.BuildDataLossQuestion(new SplitDataLossPreview("Legacy SCD", losses, 0));
            Assert.Equal(25, request.Details!.Count);

            await InspectWarning(PhysicalKey.Escape);
            await InspectWarning(PhysicalKey.Enter);

            async Task InspectWarning(PhysicalKey dismissal)
            {
                var dialog = new QuestionDialog(request);
                var decision = dialog.ShowDialog<QuestionResult>(owner);
                Dispatcher.UIThread.RunJobs();

                var details = dialog.FindControl<ScrollViewer>("QuestionDetails")!;
                var buttons = dialog.FindControl<UniformGrid>("Actions")!.Children.OfType<Button>().ToArray();
                var cancel = Assert.Single(buttons, button => button.IsCancel && button.IsDefault);
                var save = Assert.Single(buttons, button => !button.IsCancel && !button.IsDefault);
                Assert.Equal(detailsName, ControlAutomationPeer.CreatePeerForElement(details).GetName());
                Assert.True(details.Extent.Height > details.Viewport.Height);
                Assert.True(cancel.Focus());

                Press(PhysicalKey.Tab);
                Assert.Same(details, dialog.FocusManager?.GetFocusedElement());
                Press(PhysicalKey.PageDown);
                Assert.True(details.Offset.Y > 0);
                Assert.False(decision.IsCompleted);

                Press(PhysicalKey.Tab);
                Assert.Same(save, dialog.FocusManager?.GetFocusedElement());
                if (dismissal == PhysicalKey.Enter)
                {
                    Press(PhysicalKey.Tab, RawInputModifiers.Shift);
                    Assert.Same(details, dialog.FocusManager?.GetFocusedElement());
                }

                dialog.KeyPressQwerty(dismissal, RawInputModifiers.None);
                Assert.Equal(QuestionResult.Cancel, await decision.WaitAsync(TimeSpan.FromSeconds(5)));

                void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
                {
                    dialog.KeyPressQwerty(key, modifiers);
                    dialog.KeyReleaseQwerty(key, modifiers);
                    Dispatcher.UIThread.RunJobs();
                }
            }
        }
        finally
        {
            owner.Close();
            localization.SetCulture(previousCulture);
            localization.Unregister(localizationNamespace);
        }
    }

    [AvaloniaTheory]
    [InlineData(1.0, "en")]
    [InlineData(1.5, "en")]
    [InlineData(2.0, "lt")]
    public async Task BothWizardStepsKeepKeyboardNavigationInsideTheHostWindow(double scaling, string cultureName)
    {
        const string localizationNamespace = "plugins.SkyCD.Plugin.Feature.Split";
        using var workspace = new TestWorkspace();
        var viewModel = new SplitDialogViewModel("catalog", 12, workspace.CreateDirectory(new string('a', 100)),
            [new SplitFormatOption("json", "JSON", "json", [".json"])], "json",
            (_, _, _) => Task.FromResult(new SplitResult([], 0)))
        {
            EntriesPerPart = "invalid"
        };
        var editor = new SplitEditor { DataContext = viewModel };
        var owner = new Window();
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        localization.Register(localizationNamespace, new SplitPlugin());
        owner.Show();
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo(cultureName));
            var host = new AvaloniaHostDialogApi(() => owner);
            var showing = host.ShowAsync(new HostWindowRequest("Split", 480, 340, () => editor));
            Dispatcher.UIThread.RunJobs();
            var window = Assert.IsType<Window>(TopLevel.GetTopLevel(editor));
            window.SetRenderScaling(scaling);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(scaling, window.RenderScaling);
            var branding = Assert.Single(editor.GetVisualDescendants().OfType<WizardBrandPanel>());
            Assert.True(branding.Bounds.Width > 0);
            var cancel = Assert.Single(editor.GetVisualDescendants().OfType<Button>(), button => button.IsCancel);
            var firstCancelPosition = cancel.TranslatePoint(default, window);
            var firstAction = Assert.Single(editor.GetVisualDescendants().OfType<Button>(), button =>
                button.IsDefault && button.IsEffectivelyVisible);
            Assert.Same(viewModel.NextCommand, firstAction.Command);
            var entries = editor.FindControl<TextBox>("EntriesInput")!;
            var format = editor.FindControl<ComboBox>("FormatPicker")!;
            var size = Assert.Single(editor.GetVisualDescendants().OfType<TextBox>(), control =>
                control.IsEffectivelyVisible && control != entries);
            var unit = Assert.Single(editor.GetVisualDescendants().OfType<ComboBox>(), control =>
                control.IsEffectivelyVisible);
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(size)));
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(unit)));
            Assert.NotEqual(AutomationProperties.GetName(size), AutomationProperties.GetName(unit));

            Assert.True(firstAction.Focus());
            PressEnter(window);
            Assert.False(viewModel.IsOutputStep);
            Assert.Same(entries, window.FocusManager?.GetFocusedElement());
            Assert.Equal("invalid", entries.Text);
            Assert.NotEmpty(viewModel.ErrorText);
            var entriesPeer = ControlAutomationPeer.CreatePeerForElement(entries);
            Assert.Equal(viewModel.ErrorText, entriesPeer.GetHelpText());
            Assert.True(firstAction.Focus());
            PressEnter(window);
            Assert.Same(entries, window.FocusManager?.GetFocusedElement());
            Assert.Equal(viewModel.ErrorText, entriesPeer.GetHelpText());
            var error = Assert.Single(editor.GetVisualDescendants().OfType<TextBlock>(), control =>
                control.IsEffectivelyVisible && control.Text == viewModel.ErrorText);
            Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(error));

            entries.Text = "5";
            Assert.Empty(viewModel.ErrorText);
            Assert.True(string.IsNullOrEmpty(entriesPeer.GetHelpText()));
            size.Text = "invalid";
            PressEnter(window);
            Assert.False(viewModel.IsOutputStep);
            Assert.Same(size, window.FocusManager?.GetFocusedElement());
            Assert.Equal("invalid", size.Text);
            var sizePeer = ControlAutomationPeer.CreatePeerForElement(size);
            var sizeHint = localization.Get(SplitKeys.PartSizeHint);
            Assert.Equal(viewModel.ErrorText + Environment.NewLine + sizeHint, sizePeer.GetHelpText());
            size.Text = string.Empty;
            Assert.Empty(viewModel.ErrorText);
            Assert.Equal(sizeHint, sizePeer.GetHelpText());
            PressEnter(window);
            Dispatcher.UIThread.RunJobs();
            Assert.True(viewModel.IsOutputStep);
            Assert.Same(format, window.FocusManager?.GetFocusedElement());
            Assert.Equal(firstCancelPosition, cancel.TranslatePoint(default, window));
            var visibleActions = editor.GetVisualDescendants().OfType<Button>()
                .Where(button => button.IsEffectivelyVisible &&
                    (button.IsCancel || button.IsDefault || ReferenceEquals(button.Command, viewModel.BackCommand)))
                .ToArray();
            Assert.Equal(3, visibleActions.Length);
            foreach (var button in visibleActions)
            {
                var top = button.TranslatePoint(default, window)!.Value;
                var bottom = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), window)!.Value;
                Assert.InRange(top.X, 0, bottom.X);
                Assert.InRange(top.Y, 0, bottom.Y);
                Assert.InRange(bottom.X, top.X, window.ClientSize.Width);
                Assert.InRange(bottom.Y, top.Y, window.ClientSize.Height);
            }

            var back = Assert.Single(visibleActions, button => ReferenceEquals(button.Command, viewModel.BackCommand));
            Assert.True(back.Focus());
            PressEnter(window);
            Dispatcher.UIThread.RunJobs();
            Assert.False(viewModel.IsOutputStep);
            Assert.Same(entries, window.FocusManager?.GetFocusedElement());

            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await showing.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            owner.Close();
            localization.SetCulture(previousCulture);
            localization.Unregister(localizationNamespace);
        }
    }

    [AvaloniaTheory]
    [InlineData("en", "generates an invalid file name", "full path is too long", "Choose an output folder you can write to")]
    [InlineData("lt", "sugeneruoja netinkamą failo pavadinimą", "kelias yra per ilgas", "į kurį galite rašyti")]
    public async Task GeneratedNamesAndFolderFailuresFocusTheCorrectInput(
        string cultureName, string invalidNameText, string longTargetText, string badFolderText)
    {
        const string localizationNamespace = "plugins.SkyCD.Plugin.Feature.Split";
        using var workspace = new TestWorkspace();
        var output = workspace.CreateDirectory("parts");
        var blockedFolder = Path.Combine(workspace.CreateFile("block", "keep"), "parts");
        var planner = new SplitPlanner(new StagingSaveHost());
        CatalogEntry[] entries =
        [
            new("entry", "readme.txt", "/readme.txt", null, CatalogEntryKind.File, 1, new Dictionary<string, string>())
        ];
        var viewModel = new SplitDialogViewModel("vol:1.json", entries.Length, output,
            [new SplitFormatOption("json", "JSON", "json", [".json"])], "json",
            (request, progress, token) =>
                planner.SplitAsync(entries, request, _ => Task.FromResult(true), progress, token));
        var editor = new SplitEditor { DataContext = viewModel };
        var window = new Window { Width = 480, Height = 340, Content = editor };
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        localization.Register(localizationNamespace, new SplitPlugin());
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo(cultureName));
            window.Show();
            viewModel.NextCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var folder = editor.FindControl<TextBox>("OutputFolderInput")!;
            var pattern = editor.FindControl<TextBox>("PatternInput")!;
            var split = Assert.Single(editor.GetVisualDescendants().OfType<Button>(), button =>
                button.IsEffectivelyVisible && ReferenceEquals(button.Command, viewModel.SplitCommand));

            pattern.Text = "{source}-{n}.json";
            await SubmitAndCheck(pattern, invalidNameText);
            Assert.Equal("{source}-{n}.json", pattern.Text);

            pattern.Text = new string('x', 5000) + "-{n}.json";
            await SubmitAndCheck(pattern, longTargetText);
            Assert.Empty(Directory.GetFileSystemEntries(output));

            pattern.Text = "part-{n}.json";
            folder.Text = blockedFolder;
            await SubmitAndCheck(folder, badFolderText);
            Assert.Equal("keep", File.ReadAllText(Path.GetDirectoryName(blockedFolder)!));

            async Task SubmitAndCheck(Control expectedFocus, string expectedMessage)
            {
                Assert.True(split.Focus());
                PressEnter(window);
                var completion = viewModel.SplitCommand.ExecutionTask;
                Assert.NotNull(completion);
                await completion;
                Dispatcher.UIThread.RunJobs();
                Assert.Contains(expectedMessage, viewModel.ErrorText, StringComparison.Ordinal);
                Assert.Same(expectedFocus, window.FocusManager?.GetFocusedElement());
                Assert.StartsWith(viewModel.ErrorText, ControlAutomationPeer.CreatePeerForElement(expectedFocus).GetHelpText());
            }
        }
        finally
        {
            window.Close();
            localization.SetCulture(previousCulture);
            localization.Unregister(localizationNamespace);
        }
    }

    private sealed class StagingSaveHost : ICatalogSaveHostApi
    {
        public IReadOnlyList<FileFormatDescriptor> GetRewritableFormats() => [];

        public string ResolveRewritableFormatId(string? path) => "json";

        public IReadOnlyList<FileFormatDataLossItem> CollectCatalogScopeItems() => [];

        public IReadOnlyList<FileFormatDataLossItem> AssessDataLoss(string formatId, string fileName,
            IReadOnlyList<CatalogEntry> entries, IReadOnlyList<FileFormatDataLossItem> catalogScopeItems) => [];

        public Task WriteAsync(string formatId, string fileName, Stream target,
            IReadOnlyList<CatalogEntry> entries, IReadOnlyList<FileFormatDataLossItem> catalogScopeItems,
            CancellationToken cancellationToken = default) => target.WriteAsync(new byte[] { 1 }, cancellationToken).AsTask();

        public Task WriteFileAsync(string formatId, string path, IReadOnlyList<CatalogEntry> entries,
            IReadOnlyList<FileFormatDataLossItem> catalogScopeItems, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("lt")]
    public async Task ResizingTheHostedOutputStepKeepsEveryActionVisibleAndKeyboardReachable(string cultureName)
    {
        const string localizationNamespace = "plugins.SkyCD.Plugin.Feature.Split";
        using var workspace = new TestWorkspace();
        var viewModel = new SplitDialogViewModel("catalog", 12, workspace.Root,
            [new SplitFormatOption("json", "JSON", "json", [".json"])], "json",
            (_, _, _) => Task.FromResult(new SplitResult([], 0)));
        var editor = new SplitEditor { DataContext = viewModel };
        var owner = new Window();
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        localization.Register(localizationNamespace, new SplitPlugin());
        owner.Show();
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo(cultureName));
            var host = new AvaloniaHostDialogApi(() => owner);
            var showing = host.ShowAsync(new HostWindowRequest("Split", 480, 340, () => editor));
            Dispatcher.UIThread.RunJobs();
            var window = Assert.IsType<Window>(TopLevel.GetTopLevel(editor));
            viewModel.NextCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            var actions = editor.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible)
                .ToArray();
            var back = Assert.Single(actions, button => ReferenceEquals(button.Command, viewModel.BackCommand));
            var split = Assert.Single(actions, button => ReferenceEquals(button.Command, viewModel.SplitCommand));
            var cancel = Assert.Single(actions, button => button.IsCancel);

            foreach (var width in new[] { 480, 300, 280 })
            {
                window.Width = width;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(width, window.ClientSize.Width, 0);
                foreach (var button in new[] { back, split, cancel })
                {
                    var top = button.TranslatePoint(default, window)!.Value;
                    var bottom = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), window)!.Value;
                    Assert.InRange(top.X, 0, bottom.X);
                    Assert.InRange(top.Y, 0, bottom.Y);
                    Assert.InRange(bottom.X, top.X, window.ClientSize.Width);
                    Assert.InRange(bottom.Y, top.Y, window.ClientSize.Height);
                }

                if (width == 480)
                {
                    Assert.True(Application.Current!.TryGetResource("SkyInsetLg", null, out var resource));
                    var inset = Assert.IsType<Thickness>(resource);
                    var cancelRight = cancel.TranslatePoint(new Point(cancel.Bounds.Width, 0), window)!.Value.X;
                    Assert.Equal(inset.Right, window.ClientSize.Width - cancelRight, 1);
                }
                else
                {
                    Assert.True(cancel.TranslatePoint(default, window)!.Value.Y >
                        back.TranslatePoint(default, window)!.Value.Y);
                }
            }

            Assert.True(back.Focus());
            Tab(RawInputModifiers.None);
            Assert.Same(split, window.FocusManager?.GetFocusedElement());
            Tab(RawInputModifiers.None);
            Assert.Same(cancel, window.FocusManager?.GetFocusedElement());
            Tab(RawInputModifiers.Shift);
            Assert.Same(split, window.FocusManager?.GetFocusedElement());
            Tab(RawInputModifiers.Shift);
            Assert.Same(back, window.FocusManager?.GetFocusedElement());
            PressEnter(window);
            Assert.False(viewModel.IsOutputStep);

            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await showing.WaitAsync(TimeSpan.FromSeconds(5));

            void Tab(RawInputModifiers modifiers)
            {
                window.KeyPressQwerty(PhysicalKey.Tab, modifiers);
                window.KeyReleaseQwerty(PhysicalKey.Tab, modifiers);
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            owner.Close();
            localization.SetCulture(previousCulture);
            localization.Unregister(localizationNamespace);
        }
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("lt")]
    public async Task HostedFormKeepsLabelsAndInputsUsableAtNarrowWidths(string cultureName)
    {
        const string localizationNamespace = "plugins.SkyCD.Plugin.Feature.Split";
        using var workspace = new TestWorkspace();
        var viewModel = new SplitDialogViewModel("catalog", 12, workspace.CreateDirectory(new string('a', 100)),
            [new SplitFormatOption("json", "JSON", "json", [".json"])], "json",
            (_, _, _) => Task.FromResult(new SplitResult([], 0)));
        var editor = new SplitEditor { DataContext = viewModel };
        var owner = new Window();
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        localization.Register(localizationNamespace, new SplitPlugin());
        owner.Show();
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo(cultureName));
            var host = new AvaloniaHostDialogApi(() => owner);
            var showing = host.ShowAsync(new HostWindowRequest("Split", 480, 340, () => editor));
            Dispatcher.UIThread.RunJobs();
            var window = Assert.IsType<Window>(TopLevel.GetTopLevel(editor));
            var brand = Assert.Single(editor.GetVisualDescendants().OfType<WizardBrandPanel>());
            var entries = editor.FindControl<TextBox>("EntriesInput")!;
            var size = editor.FindControl<TextBox>("SizeInput")!;
            var units = editor.FindControl<ComboBox>("SizeUnitPicker")!;
            var format = editor.FindControl<ComboBox>("FormatPicker")!;
            var folder = editor.FindControl<TextBox>("OutputFolderInput")!;
            var pattern = editor.FindControl<TextBox>("PatternInput")!;

            foreach (var width in new[] { 480, 300, 280, 240, 480 })
            {
                window.Width = width;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(width, window.ClientSize.Width, 0);
                Assert.Equal(width == 480, brand.IsEffectivelyVisible);
                AssertField(entries, SplitKeys.EntriesPerPart);
                AssertField(size, SplitKeys.PartSize);
                Assert.Equal(localization.Get(SplitKeys.PartSizeUnit), AutomationProperties.GetName(units));
                AssertFitsHorizontally(units);

                viewModel.NextCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                var browse = Assert.Single(editor.GetVisualDescendants().OfType<Button>(), button =>
                    button.IsEffectivelyVisible && Equals(button.Content, localization.Get(UiKeys.Browse)));
                AssertField(format, SplitKeys.SavingFormat);
                AssertField(folder, SplitKeys.OutputFolder);
                AssertField(pattern, SplitKeys.FileNamePattern);
                AssertFitsHorizontally(browse);
                if (width != 480)
                {
                    var folderBottom = folder.TranslatePoint(new Point(0, folder.Bounds.Height), window)!.Value.Y;
                    var browseTop = browse.TranslatePoint(default, window)!.Value.Y;
                    Assert.True(browseTop >= folderBottom, "Browse should sit below the full-width folder field.");
                }

                if (width == 240)
                {
                    Assert.Same(format, window.FocusManager?.GetFocusedElement());
                    Tab();
                    Assert.Same(folder, window.FocusManager?.GetFocusedElement());
                    Tab();
                    Assert.Same(browse, window.FocusManager?.GetFocusedElement());
                    Tab();
                    Assert.Same(pattern, window.FocusManager?.GetFocusedElement());
                    pattern.Text = "bad.json";
                    await viewModel.SplitCommand.ExecuteAsync(null);
                    Dispatcher.UIThread.RunJobs();
                    Assert.Same(pattern, window.FocusManager?.GetFocusedElement());
                    Assert.NotEmpty(viewModel.ErrorText);
                    Assert.StartsWith(viewModel.ErrorText, ControlAutomationPeer.CreatePeerForElement(pattern).GetHelpText());
                    AssertField(pattern, SplitKeys.FileNamePattern);
                    var error = Assert.Single(editor.GetVisualDescendants().OfType<TextBlock>(), label =>
                        label.IsEffectivelyVisible && label.Text == viewModel.ErrorText);
                    AssertFitsHorizontally(error);
                    pattern.Text = "part #N.json";
                }

                viewModel.BackCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
            }

            window.Close();
            await showing.WaitAsync(TimeSpan.FromSeconds(5));

            void AssertField(Control control, string labelKey)
            {
                var name = localization.Get(labelKey);
                Assert.Equal(name, AutomationProperties.GetName(control));
                Assert.True(control.Bounds.Width >= 80, $"Field '{name}' is only {control.Bounds.Width} pixels wide at {window.ClientSize.Width} pixels.");
                AssertFitsHorizontally(control);
                var label = Assert.Single(editor.GetVisualDescendants().OfType<TextBlock>(), text =>
                    text.IsEffectivelyVisible && text.Text == name);
                Assert.True(label.TextLayout.Width <= label.Bounds.Width + 1, $"Label '{name}' overflows.");
                AssertFitsHorizontally(label);
            }

            void AssertFitsHorizontally(Control control)
            {
                Assert.True(control.IsEffectivelyVisible);
                var left = control.TranslatePoint(default, window)!.Value.X;
                var right = control.TranslatePoint(new Point(control.Bounds.Width, 0), window)!.Value.X;
                Assert.InRange(left, 0, right);
                Assert.InRange(right, left, window.ClientSize.Width);
            }

            void Tab()
            {
                window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            owner.Close();
            localization.SetCulture(previousCulture);
            localization.Unregister(localizationNamespace);
        }
    }

    private static void PressEnter(Window window)
    {
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task LithuanianOutputErrorsFocusTheFieldAndKeepLongFeedbackScrollable()
    {
        const string localizationNamespace = "plugins.SkyCD.Plugin.Feature.Split";
        using var workspace = new TestWorkspace();
        var existingFile = workspace.CreateFile("catalog.json", "catalog");
        var conflictPath = Path.Combine(workspace.Root, new string('a', 500), "part 1.json");
        var viewModel = new SplitDialogViewModel("catalog", 12, existingFile,
            [new SplitFormatOption("json", "JSON", "json", [".json"])], "json",
            (_, _, _) => Task.FromException<SplitResult>(new SplitOutputConflictException(conflictPath)));
        var editor = new SplitEditor { DataContext = viewModel };
        var window = new Window { Width = 480, Height = 340, Content = editor };
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        localization.Register(localizationNamespace, new SplitPlugin());
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo("lt"));
            window.Show();
            viewModel.NextCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var folder = editor.FindControl<TextBox>("OutputFolderInput")!;
            var pattern = editor.FindControl<TextBox>("PatternInput")!;
            var split = Assert.Single(editor.GetVisualDescendants().OfType<Button>(), button =>
                button.IsEffectivelyVisible && ReferenceEquals(button.Command, viewModel.SplitCommand));

            Assert.True(split.Focus());
            PressEnter(window);
            Assert.Same(folder, window.FocusManager?.GetFocusedElement());
            Assert.Equal(existingFile, folder.Text);
            Assert.Contains("išvesties aplanko kelią", viewModel.ErrorText, StringComparison.Ordinal);
            var folderPeer = ControlAutomationPeer.CreatePeerForElement(folder);
            Assert.Equal(viewModel.ErrorText, folderPeer.GetHelpText());

            folder.Text = workspace.Root;
            Assert.Empty(viewModel.ErrorText);
            Assert.True(string.IsNullOrEmpty(folderPeer.GetHelpText()));
            pattern.Text = "bad.json";
            Assert.True(split.Focus());
            PressEnter(window);
            Assert.Same(pattern, window.FocusManager?.GetFocusedElement());
            Assert.Equal("bad.json", pattern.Text);
            Assert.Contains("Įveskite failo pavadinimą", viewModel.ErrorText, StringComparison.Ordinal);
            var patternPeer = ControlAutomationPeer.CreatePeerForElement(pattern);
            var patternHint = localization.Get(SplitKeys.PatternHint);
            Assert.Equal(viewModel.ErrorText + Environment.NewLine + patternHint, patternPeer.GetHelpText());

            pattern.Text = "part {n}.json";
            Assert.Empty(viewModel.ErrorText);
            Assert.Equal(patternHint, patternPeer.GetHelpText());
            await viewModel.SplitCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(pattern, window.FocusManager?.GetFocusedElement());
            Assert.Contains("jau užimtas", viewModel.ErrorText, StringComparison.Ordinal);
            Assert.Contains(conflictPath, viewModel.ErrorText, StringComparison.Ordinal);
            var error = Assert.Single(editor.GetVisualDescendants().OfType<TextBlock>(), control =>
                control.IsEffectivelyVisible && control.Text == viewModel.ErrorText);
            var errorScroll = error.FindAncestorOfType<ScrollViewer>();
            Assert.NotNull(errorScroll);
            Assert.True(errorScroll.Extent.Height > errorScroll.Viewport.Height);
            Assert.True(errorScroll.Focus());
            Assert.True(folder.Bounds.Height > 0);
            var splitBottom = split.TranslatePoint(new Point(split.Bounds.Width, split.Bounds.Height), window)!.Value;
            Assert.InRange(splitBottom.Y, 0, window.ClientSize.Height);
        }
        finally
        {
            window.Close();
            localization.SetCulture(previousCulture);
            localization.Unregister(localizationNamespace);
        }
    }

    [AvaloniaTheory]
    [InlineData("en", "Writing parts (0 of 1 complete)…", "Cancelling split…", "Split cancelled.")]
    [InlineData("lt", "Įrašomos dalys (baigta 0 iš 1)…", "Skaidymas atšaukiamas…", "Skaidymas atšauktas.")]
    public async Task FirstPartShowsWritingAndCancellationUntilTheStagedFileIsRemoved(
        string cultureName, string writingText, string cancellingText, string cancelledText)
    {
        const string localizationNamespace = "plugins.SkyCD.Plugin.Feature.Split";
        using var workspace = new TestWorkspace();
        var output = workspace.CreateDirectory("parts");
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWriter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var planner = new SplitPlanner(new GatedSplitSaveHost(started, releaseWriter.Task));
        CatalogEntry[] entries =
        [
            new("entry", "readme.txt", "/readme.txt", null, CatalogEntryKind.File, 1, new Dictionary<string, string>())
        ];
        IProgress<SplitProgress>? runProgress = null;
        var viewModel = new SplitDialogViewModel("catalog", entries.Length, output,
            [new SplitFormatOption("json", "JSON", "json", [".json"])], "json",
            (request, progress, token) =>
            {
                runProgress = progress;
                return planner.SplitAsync(entries, request, _ => Task.FromResult(true), progress, token);
            });
        var editor = new SplitEditor { DataContext = viewModel };
        var owner = new Window();
        var localization = LocalizationService.Current;
        var previousCulture = localization.CurrentCulture;
        localization.Register(localizationNamespace, new SplitPlugin());
        owner.Show();
        try
        {
            localization.SetCulture(CultureInfo.GetCultureInfo(cultureName));
            var host = new AvaloniaHostDialogApi(() => owner);
            var showing = host.ShowAsync(new HostWindowRequest("Split", 480, 340, () => editor));
            Dispatcher.UIThread.RunJobs();
            var window = Assert.IsType<Window>(TopLevel.GetTopLevel(editor));
            viewModel.NextCommand.Execute(null);
            var run = viewModel.SplitCommand.ExecuteAsync(null);
            try
            {
                var token = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Dispatcher.UIThread.RunJobs();

                var bar = Assert.Single(editor.GetVisualDescendants().OfType<ProgressBar>());
                Assert.True(bar.IsEffectivelyVisible);
                Assert.False(bar.IsIndeterminate);
                Assert.Equal(0, bar.Value);
                var status = Assert.Single(editor.GetVisualDescendants().OfType<TextBlock>(),
                    block => block.IsEffectivelyVisible && block.Text == writingText);
                Assert.EndsWith(".tmp", Assert.Single(Directory.GetFiles(output)));

                window.Close();
                Dispatcher.UIThread.RunJobs();
                Assert.True(token.IsCancellationRequested);
                Assert.True(window.IsVisible);
                Assert.True(viewModel.IsBusy);
                Assert.Equal(cancellingText, status.Text);

                runProgress!.Report(new SplitProgress(1, 1, 1, 1));
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(cancellingText, status.Text);
                Assert.Equal(0, bar.Value);
            }
            finally
            {
                releaseWriter.TrySetResult();
                await run.WaitAsync(TimeSpan.FromSeconds(5));
            }

            Assert.False(viewModel.IsBusy);
            Assert.StartsWith(cancelledText, viewModel.StatusText);
            Assert.Empty(Directory.GetFiles(output));
            Assert.True(window.IsVisible);
            window.Close();
            await showing.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            owner.Close();
            localization.SetCulture(previousCulture);
            localization.Unregister(localizationNamespace);
        }
    }

    private sealed class GatedSplitSaveHost(TaskCompletionSource<CancellationToken> started, Task release)
        : ICatalogSaveHostApi
    {
        public IReadOnlyList<FileFormatDescriptor> GetRewritableFormats() => [];

        public string ResolveRewritableFormatId(string? path) => "json";

        public IReadOnlyList<FileFormatDataLossItem> CollectCatalogScopeItems() => [];

        public IReadOnlyList<FileFormatDataLossItem> AssessDataLoss(string formatId, string fileName,
            IReadOnlyList<CatalogEntry> entries, IReadOnlyList<FileFormatDataLossItem> catalogScopeItems) => [];

        public async Task WriteAsync(string formatId, string fileName, Stream target,
            IReadOnlyList<CatalogEntry> entries, IReadOnlyList<FileFormatDataLossItem> catalogScopeItems,
            CancellationToken cancellationToken = default)
        {
            await target.WriteAsync(new byte[] { 1 }, cancellationToken);
            started.SetResult(cancellationToken);
            await release;
            cancellationToken.ThrowIfCancellationRequested();
        }

        public Task WriteFileAsync(string formatId, string path, IReadOnlyList<CatalogEntry> entries,
            IReadOnlyList<FileFormatDataLossItem> catalogScopeItems, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    [AvaloniaFact]
    public async Task ClosingTheBusyWindowCancelsAndKeepsItOpenUntilCleanupFinishes()
    {
        using var workspace = new TestWorkspace();
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var viewModel = new SplitDialogViewModel("catalog", 1, workspace.CreateDirectory("parts"),
            [new SplitFormatOption("json", "JSON", "json", [".json"])], "json",
            async (_, _, cancellationToken) =>
            {
                started.SetResult(cancellationToken);
                await finishCleanup.Task;
                cancellationToken.ThrowIfCancellationRequested();
                return new SplitResult([], 0);
            });
        var editor = new SplitEditor { DataContext = viewModel };
        var attached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        editor.AttachedToVisualTree += (_, _) => attached.TrySetResult();
        var owner = new Window();
        owner.Show();
        try
        {
            var host = new AvaloniaHostDialogApi(() => owner);
            var dialog = host.ShowAsync(new HostWindowRequest("Split", 600, 400, () => editor));
            await attached.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var window = Assert.IsType<Window>(TopLevel.GetTopLevel(editor));
            var split = viewModel.SplitCommand.ExecuteAsync(null);
            try
            {
                var cancellationToken = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

                window.Close();

                Assert.True(cancellationToken.IsCancellationRequested);
                Assert.True(window.IsVisible);
                Assert.False(dialog.IsCompleted);
            }
            finally
            {
                finishCleanup.SetResult();
                await split;
            }

            Assert.False(viewModel.IsBusy);
            Assert.True(window.IsVisible);
            window.Close();
            await dialog.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            owner.Close();
        }
    }
}
