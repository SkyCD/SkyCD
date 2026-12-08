using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input.Raw;
using Avalonia.Input;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using IconPacks.Avalonia;
using SkyCD.UI.Controls.Inputs;
using SkyCD.App.Views;
using SkyCD.Presentation.Views;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Capture;
using SkyCD.UI.Localization;
using Xunit;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.UI.Tests;

/// <summary>
/// Issues #823, #826, and #1994: the Add To List dialog keeps one fixed size while the source type is
/// switched. The source content flexes, the OK/Cancel row stays anchored, and the bordered source
/// column stretches to the bottom of the content area. Issue #1313 moved validation errors out of a
/// window footer and inline beside the failing field.
/// </summary>
public sealed class AddToListWindowLayoutTests
{
    private static readonly SourceKind[] CaptureKinds =
    [
        new("file", "File", "Video file", UseFilePicker: true),
        new("camera", "Local device", "Camera", UseDevicePicker: true),
        new("url", "JPEG URL", "URL"),
    ];

    private static readonly SourceDevice[] CaptureDevices =
    [
        new("0", "Integrated camera"),
    ];

    private static readonly AddToListSourceMode[] SourceModes =
    [
        AddToListSourceMode.Media,
        AddToListSourceMode.Folder,
        AddToListSourceMode.Internet,
        AddToListSourceMode.TitleOnly,
        AddToListSourceMode.FromAccount,
        AddToListSourceMode.CaptureSource,
    ];

    private const double WindowWidth = 445.0;
    private const double WindowHeight = 568.0;

    // Width available to the right-hand column after the 8 px margin, the 89 px source column and the 8 px gap.

    private sealed class FakeDriveProvider : IMediaDriveProvider
    {
        public event EventHandler? DrivesChanged
        {
            add { }
            remove { }
        }

        public IReadOnlyList<MediaDriveInfo> GetSupportedDrives() =>
        [
            new MediaDriveInfo(
                "D:",
                "DATA",
                "D:\\",
                DriveType.Fixed,
                IsReady: true,
                AvailableFreeSpace: 1024,
                TotalFreeSpace: 2048,
                TotalSize: 4096),
        ];

        public MediaDriveInfo? GetDrive(string drivePathOrName) => GetSupportedDrives()[0];
    }


    private sealed class FakeCaptureProvider : ISourceFactoryPluginCapability, ICaptureUrlExamples
    {
        public IReadOnlyList<CaptureUrlOption> CaptureUrlExamples { get; } =
            [new("Road camera", "https://example.com/live.m3u8")];

        public TaskCompletionSource<SourceConfiguration> PreviewRequested { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string ProviderId => "test-capture";

        public string DisplayName => "Motion detector";

        public event EventHandler? SourcesChanged
        {
            add { }
            remove { }
        }

        public IReadOnlyList<SourceKind> GetSourceKinds() => CaptureKinds;

        public IReadOnlyList<SourceDevice> GetDevices(string kindId) => CaptureDevices;

        public Task<SourceProbeResult> ProbeAsync(SourceConfiguration configuration,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(SourceProbeResult.Available());

        public Task<SourcePreviewResult> CapturePreviewAsync(SourceConfiguration configuration,
            CancellationToken cancellationToken = default)
        {
            PreviewRequested.TrySetResult(configuration);
            return Task.FromResult(SourcePreviewResult.Failed("No frame"));
        }

        public IReadOnlyList<SourceConfiguration> GetSources() => [];

        public Task<SourceConfiguration> AddSourceAsync(SourceDraft draft,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new SourceConfiguration("source", draft.KindId, draft.Location,
                draft.DestinationFolder, draft.CatalogFolder, draft.Label));

        public Task RemoveSourceAsync(string sourceId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public IReadOnlyList<SourceDetectorDescriptor> GetDetectors() => [];

        public SourceDetectorSettings GetDetectorSettings() => new(null, new Dictionary<string, double>());

        public Task SaveDetectorSettingsAsync(SourceDetectorSettings settings,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    [AvaloniaFact]
    public void Window_UsesFixedSizeWithoutSizeToContent()
    {
        using var fixture = ShowWindow(AddToListSourceMode.Media);
        var window = fixture.Window;

        Assert.Equal(SizeToContent.Manual, window.SizeToContent);
        Assert.False(window.CanResize);
        Assert.Equal(WindowWidth, window.Width);
        Assert.Equal(WindowHeight, window.Height);
        Assert.Equal(WindowWidth, window.Bounds.Width);
        Assert.Equal(WindowHeight, window.Bounds.Height);
    }

    [AvaloniaTheory]
    [InlineData(AddToListSourceMode.Media)]
    [InlineData(AddToListSourceMode.Folder)]
    [InlineData(AddToListSourceMode.Internet)]
    [InlineData(AddToListSourceMode.TitleOnly)]
    [InlineData(AddToListSourceMode.FromAccount)]
    [InlineData(AddToListSourceMode.CaptureSource)]
    public void StandardSourceFormFitsWithoutScrolling(AddToListSourceMode mode)
    {
        using var fixture = ShowWindow(mode);
        var viewer = fixture.Window.FindControl<ScrollViewer>("SourceFieldsScrollViewer")!;
        var scrollBars = viewer.GetVisualDescendants().OfType<ScrollBar>();
        Assert.True(viewer.Extent.Height <= viewer.Viewport.Height + 1,
            $"{mode}: content height {viewer.Extent.Height} exceeds viewport {viewer.Viewport.Height}.");
        Assert.DoesNotContain(scrollBars, bar => bar.Orientation == Orientation.Vertical && bar.IsEffectivelyVisible);
    }

    [AvaloniaTheory]
    [InlineData(AddToListSourceMode.Media, "en")]
    [InlineData(AddToListSourceMode.Media, "lt")]
    [InlineData(AddToListSourceMode.Folder, "en")]
    [InlineData(AddToListSourceMode.Folder, "lt")]
    [InlineData(AddToListSourceMode.Internet, "en")]
    [InlineData(AddToListSourceMode.Internet, "lt")]
    [InlineData(AddToListSourceMode.TitleOnly, "en")]
    [InlineData(AddToListSourceMode.TitleOnly, "lt")]
    [InlineData(AddToListSourceMode.FromAccount, "en")]
    [InlineData(AddToListSourceMode.FromAccount, "lt")]
    [InlineData(AddToListSourceMode.CaptureSource, "en")]
    [InlineData(AddToListSourceMode.CaptureSource, "lt")]
    public void SourceForm_EndsFlushWithActionsUnlessTheScrollBarNeedsItsGutter(
        AddToListSourceMode mode, string cultureName)
    {
        // Issue #2528: a permanent right margin kept the form short of the Cancel button even when
        // nothing scrolled; the gutter must only exist while the vertical scrollbar is shown.
        var previousCulture = LocalizationService.Current.CurrentCulture;
        try
        {
            LocalizationService.Current.SetCulture(CultureInfo.GetCultureInfo(cultureName));
            using var fixture = ShowWindow(mode);
            var viewer = fixture.Window.FindControl<ScrollViewer>("SourceFieldsScrollViewer")!;
            var form = fixture.Window.FindControl<Grid>("SourceFormGrid")!;
            var cancel = FindButton(fixture.Root, UiKeys.Cancel);

            var formBounds = BoundsRelativeTo(form, fixture.Root);
            var cancelBounds = BoundsRelativeTo(cancel, fixture.Root);
            var scrollBar = FindVisibleVerticalScrollBar(viewer);
            if (scrollBar is null)
            {
                Assert.DoesNotContain("scroll-gutter", form.Classes);
                Assert.Equal(cancelBounds.Right, formBounds.Right, 1);
            }
            else
            {
                Assert.Contains("scroll-gutter", form.Classes);
                Assert.Equal(BoundsRelativeTo(scrollBar, fixture.Root).Left - 8, formBounds.Right, 1);
            }

            Assert.True(formBounds.Right <= cancelBounds.Right + 1,
                $"{mode}/{cultureName}: the form overflows past the action buttons.");
        }
        finally
        {
            LocalizationService.Current.SetCulture(previousCulture);
        }
    }

    [AvaloniaFact]
    public void SourceForm_GainsAndDropsTheScrollBarGutterWithTheScrollBar()
    {
        using var fixture = ShowWindow(AddToListSourceMode.Internet);
        var viewer = fixture.Window.FindControl<ScrollViewer>("SourceFieldsScrollViewer")!;
        var form = fixture.Window.FindControl<Grid>("SourceFormGrid")!;
        var cancel = FindButton(fixture.Root, UiKeys.Cancel);

        Assert.Null(FindVisibleVerticalScrollBar(viewer));
        Assert.DoesNotContain("scroll-gutter", form.Classes);
        Assert.Equal(BoundsRelativeTo(cancel, fixture.Root).Right,
            BoundsRelativeTo(form, fixture.Root).Right, 1);

        viewer.Height = 160;
        fixture.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        fixture.Window.UpdateLayout();

        var scrollBar = Assert.IsAssignableFrom<ScrollBar>(FindVisibleVerticalScrollBar(viewer));
        Assert.Contains("scroll-gutter", form.Classes);
        Assert.Equal(BoundsRelativeTo(scrollBar, fixture.Root).Left - 8,
            BoundsRelativeTo(form, fixture.Root).Right, 1);

        viewer.Height = double.NaN;
        fixture.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        fixture.Window.UpdateLayout();

        Assert.Null(FindVisibleVerticalScrollBar(viewer));
        Assert.DoesNotContain("scroll-gutter", form.Classes);
        Assert.Equal(BoundsRelativeTo(cancel, fixture.Root).Right,
            BoundsRelativeTo(form, fixture.Root).Right, 1);
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("lt")]
    public void SourceForm_KeepsTheGutterAlignedAtHigherScaling(string cultureName)
    {
        var previousCulture = LocalizationService.Current.CurrentCulture;
        try
        {
            LocalizationService.Current.SetCulture(CultureInfo.GetCultureInfo(cultureName));
            using var fixture = ShowWindow(AddToListSourceMode.Internet);
            var viewer = fixture.Window.FindControl<ScrollViewer>("SourceFieldsScrollViewer")!;
            var form = fixture.Window.FindControl<Grid>("SourceFormGrid")!;
            var cancel = FindButton(fixture.Root, UiKeys.Cancel);

            fixture.Window.SetRenderScaling(1.5);
            Dispatcher.UIThread.RunJobs();
            fixture.Window.UpdateLayout();
            Assert.Equal(1.5, fixture.Window.RenderScaling);

            Assert.Equal(BoundsRelativeTo(cancel, fixture.Root).Right,
                BoundsRelativeTo(form, fixture.Root).Right, 1);

            viewer.Height = 160;
            fixture.Window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            fixture.Window.UpdateLayout();

            var scrollBar = Assert.IsAssignableFrom<ScrollBar>(FindVisibleVerticalScrollBar(viewer));
            Assert.Equal(BoundsRelativeTo(scrollBar, fixture.Root).Left - 8,
                BoundsRelativeTo(form, fixture.Root).Right, 1);
        }
        finally
        {
            LocalizationService.Current.SetCulture(previousCulture);
        }
    }

    private static ScrollBar? FindVisibleVerticalScrollBar(ScrollViewer viewer) =>
        viewer.GetVisualDescendants().OfType<ScrollBar>()
            .SingleOrDefault(bar => bar.Orientation == Orientation.Vertical && bar.IsEffectivelyVisible);

    [AvaloniaFact]
    public void SwitchingSources_KeepsSizeAndAnchorsBottomControls()
    {
        using var fixture = ShowWindow(AddToListSourceMode.Media);
        var window = fixture.Window;
        var initialBounds = window.Bounds;

        var sourceHost = fixture.Window.FindControl<Grid>("SourceDetailsPanel")!;
        var sourceViewer = fixture.Window.FindControl<ScrollViewer>("SourceFieldsScrollViewer")!;
        var contentColumn = fixture.Window.FindControl<Grid>("ContentColumn")!;
        var ok = FindButton(fixture.Root, UiKeys.Ok);
        var cancel = FindButton(fixture.Root, UiKeys.Cancel);
        var initialOkBounds = BoundsRelativeTo(ok, fixture.Root);
        var initialCancelBounds = BoundsRelativeTo(cancel, fixture.Root);
        foreach (var mode in SourceModes.Concat(SourceModes))
        {
            fixture.ViewModel.SelectSourceCommand.Execute(mode.ToString());
            Dispatcher.UIThread.RunJobs();

            var visibleContent = sourceHost.Children.OfType<Control>().Where(control => control.IsVisible).ToList();
            var okBounds = BoundsRelativeTo(ok, fixture.Root);
            var cancelBounds = BoundsRelativeTo(cancel, fixture.Root);
            var sourceBounds = BoundsRelativeTo(sourceViewer, fixture.Root);
            var columnBounds = BoundsRelativeTo(contentColumn, fixture.Root);

            Assert.Equal(initialOkBounds, okBounds);
            Assert.Equal(initialCancelBounds, cancelBounds);
            Assert.True(okBounds.Top - sourceBounds.Bottom >= 8);

            // Switching only swaps content: the window neither moves nor resizes, and the content fits.
            Assert.Equal(initialBounds, window.Bounds);
            if (mode == AddToListSourceMode.TitleOnly)
            {
                Assert.True(window.FindControl<StackPanel>("TargetPlacementGroup")!.IsVisible);
            }
            else
            {
                Assert.NotEmpty(visibleContent);
            }

            // Everything remains inside the window content area.
            Assert.True(okBounds.Bottom <= fixture.Root.Bounds.Height + 1,
                $"{mode}: OK row is outside the content at {okBounds.Bottom}.");
            Assert.True(cancelBounds.Bottom <= fixture.Root.Bounds.Height + 1,
                $"{mode}: Cancel row is outside the content at {cancelBounds.Bottom}.");
            Assert.True(sourceBounds.Bottom <= okBounds.Top,
                $"{mode}: source content overlaps the actions ({sourceBounds.Bottom} > {okBounds.Top}).");

            // Issue #1313: the actions own the bottom edge; no error footer sits beneath them.
            Assert.Equal(columnBounds.Bottom - 2, okBounds.Bottom, 1);
            Assert.Equal(columnBounds.Bottom - 2, cancelBounds.Bottom, 1);
            Assert.Equal(fixture.Root.Bounds.Height, columnBounds.Bottom, 1);
        }
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("lt")]
    public void SourcePanel_StretchesFromContentTopToContentBottom(string cultureName)
    {
        var previousCulture = LocalizationService.Current.CurrentCulture;
        try
        {
            LocalizationService.Current.SetCulture(CultureInfo.GetCultureInfo(cultureName));
            using var fixture = ShowWindow(AddToListSourceMode.Media);
            var panel = fixture.Window.FindControl<Border>("SourcePanel")!;
            var contentColumn = fixture.Window.FindControl<Grid>("ContentColumn")!;

            var panelBounds = BoundsRelativeTo(panel, fixture.Root);
            var columnBounds = BoundsRelativeTo(contentColumn, fixture.Root);

            Assert.Equal(0, panelBounds.Top, 1);
            Assert.Equal(columnBounds.Bottom, panelBounds.Bottom, 1);
            Assert.True(panelBounds.Height > 5 * 68,
                $"{cultureName}: source panel height {panelBounds.Height} does not extend past its buttons.");
        }
        finally
        {
            LocalizationService.Current.SetCulture(previousCulture);
        }
    }

    [AvaloniaFact]
    public void SourceButtons_KeepNaturalSizeAtTopOfStretchedPanel()
    {
        using var fixture = ShowWindow(AddToListSourceMode.Media);
        var panel = fixture.Window.FindControl<Border>("SourcePanel")!;
        var panelBounds = BoundsRelativeTo(panel, fixture.Root);
        var buttons = fixture.Root.GetVisualDescendants().OfType<Button>()
            .Where(button => button.Classes.Contains("source"))
            .ToList();

        Assert.Equal(5, buttons.Count);
        var previousBottom = panelBounds.Top;
        foreach (var button in buttons)
        {
            var buttonBounds = BoundsRelativeTo(button, fixture.Root);
            Assert.True(buttonBounds.Height >= 68,
                $"source button is shorter than its minimum at {buttonBounds.Height} px.");
            Assert.Equal(panelBounds.Left + 3, buttonBounds.Left, 1);
            Assert.Equal(panelBounds.Right - 3, buttonBounds.Right, 1);
            Assert.True(buttonBounds.Top >= previousBottom - 0.5,
                "source buttons must stay stacked top to bottom.");
            previousBottom = buttonBounds.Bottom;
        }

        // The extra height is absorbed by the panel background below the buttons.
        Assert.True(panelBounds.Bottom - previousBottom >= 10,
            $"only {panelBounds.Bottom - previousBottom} px of background left below the source buttons.");
    }

    [AvaloniaTheory]
    [InlineData("en", 1.0)]
    [InlineData("lt", 1.0)]
    [InlineData("en", 1.5)]
    [InlineData("lt", 1.5)]
    [InlineData("en", 2.0)]
    [InlineData("lt", 2.0)]
    public void SourceButtons_FitLocalizedLabelsAndRemainReachable(string cultureName, double scaling)
    {
        var previousCulture = LocalizationService.Current.CurrentCulture;
        try
        {
            LocalizationService.Current.SetCulture(CultureInfo.GetCultureInfo(cultureName));
            using var fixture = ShowWindow(AddToListSourceMode.Media);
            fixture.Window.SetRenderScaling(scaling);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(scaling, fixture.Window.RenderScaling);
            var panel = fixture.Window.FindControl<Border>("SourcePanel")!;
            var panelBounds = BoundsRelativeTo(panel, fixture.Root);
            var buttons = fixture.Root.GetVisualDescendants().OfType<Button>()
                .Where(button => button.Classes.Contains("source"))
                .ToList();
            Assert.Equal(5, buttons.Count);

            var previousBottom = panelBounds.Top;
            foreach (var button in buttons)
            {
                var buttonBounds = BoundsRelativeTo(button, fixture.Root);
                Assert.True(button.IsEffectivelyVisible, $"{cultureName}: a source button is not visible.");
                Assert.True(buttonBounds.Height >= 68,
                    $"{cultureName}: source button is shorter than 68 px ({buttonBounds.Height}).");
                Assert.True(buttonBounds.Top >= previousBottom - 0.5,
                    $"{cultureName}: source buttons are not stacked in order.");
                Assert.True(buttonBounds.Bottom <= panelBounds.Bottom + 0.5,
                    $"{cultureName}: a source button extends beyond its panel.");
                Assert.True(buttonBounds.Bottom <= fixture.Root.Bounds.Height + 0.5,
                    $"{cultureName}: a source button is outside the dialog content.");

                var icon = Assert.Single(button.GetVisualDescendants().OfType<Image>());
                Assert.Equal(40, icon.Bounds.Width, 1);
                Assert.True(icon.Bounds.Height <= 40,
                    $"{cultureName}: a source icon grew beyond its 40 px design size.");
                previousBottom = buttonBounds.Bottom;
            }

            var title = LocalizationService.Current.Get(UiKeys.TitleOnly);
            var titleButton = Assert.Single(buttons, button => button.GetVisualDescendants().OfType<TextBlock>()
                .Any(text => text.Text == title));
            var titleLabel = Assert.Single(titleButton.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == title);
            var titleButtonBounds = BoundsRelativeTo(titleButton, fixture.Root);
            var titleLabelBounds = BoundsRelativeTo(titleLabel, fixture.Root);
            Assert.True(titleLabelBounds.Bottom <= titleButtonBounds.Bottom + 0.5,
                $"{cultureName}: title label is clipped by its source button.");
            Assert.True(titleLabelBounds.Height >= MeasureWrappedText(title, titleLabel.Bounds.Width),
                $"{cultureName}: title label is shorter than its wrapped text.");

            if (cultureName == "lt")
            {
                Assert.True(titleButtonBounds.Height > 68,
                    $"Lithuanian title button should grow past its 68 px minimum, but measured {titleButtonBounds.Height} px.");
            }
        }
        finally
        {
            LocalizationService.Current.SetCulture(previousCulture);
        }
    }

    [AvaloniaFact]
    public void SwitchingSources_KeepsSourcePanelStretchedToTheBottom()
    {
        using var fixture = ShowWindow(AddToListSourceMode.Media);
        var viewModel = fixture.ViewModel;
        // Keep every source valid so the validation row cannot change the content height.
        viewModel.MediaName = "Music";
        viewModel.SourceValue = @"C:\Music";
        viewModel.InternetHost = "example.com";
        viewModel.InternetPath = "/";
        viewModel.InternetCredentials.UseAnonymous = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(viewModel.ValidationMessage);

        var panel = fixture.Window.FindControl<Border>("SourcePanel")!;
        var contentColumn = fixture.Window.FindControl<Grid>("ContentColumn")!;
        var initialBounds = BoundsRelativeTo(panel, fixture.Root);

        foreach (var mode in SourceModes)
        {
            viewModel.SelectSourceCommand.Execute(mode.ToString());
            Dispatcher.UIThread.RunJobs();

            var panelBounds = BoundsRelativeTo(panel, fixture.Root);
            var columnBounds = BoundsRelativeTo(contentColumn, fixture.Root);

            Assert.True(Math.Abs(initialBounds.Top - panelBounds.Top) <= 1,
                $"{mode}: panel top moved from {initialBounds.Top} to {panelBounds.Top}.");
            // The capture source carries its own physical destination, so the dialog destination row is
            // hidden for it and the panel follows the shorter content column.
            Assert.True(Math.Abs(columnBounds.Bottom - panelBounds.Bottom) <= 1,
                $"{mode}: panel bottom {panelBounds.Bottom} does not match the content bottom {columnBounds.Bottom}.");
        }
    }

    [AvaloniaFact]
    public void ValidationCallout_IsPositionedAboveHostWithoutMovingFields()
    {
        using var fixture = ShowWindow(AddToListSourceMode.Internet);
        var host = fixture.Window.GetVisualDescendants().OfType<TextBox>().Single(textBox =>
            AutomationProperties.GetName(textBox) == LocalizationService.Current.Get(UiKeys.InternetHost));
        var port = fixture.Window.GetVisualDescendants().OfType<TextBox>().Single(textBox =>
            AutomationProperties.GetName(textBox) == LocalizationService.Current.Get(UiKeys.Port));
        var path = fixture.Window.GetVisualDescendants().OfType<TextBox>().Single(textBox =>
            AutomationProperties.GetName(textBox) == LocalizationService.Current.Get(UiKeys.InternetPath));
        var field = fixture.Root.GetVisualDescendants().OfType<LabeledInput>().Single(field => field.Editor == host);
        var popup = field.FindControl<Popup>("FeedbackPopup")!;
        var message = field.FindControl<TextBlock>("FeedbackText")!;
        var ok = FindButton(fixture.Root, UiKeys.Ok);
        var hostBounds = BoundsRelativeTo(host, fixture.Root);
        var portBounds = BoundsRelativeTo(port, fixture.Root);
        var pathBounds = BoundsRelativeTo(path, fixture.Root);
        Assert.Equal(hostBounds.Top, portBounds.Top, 1);
        Assert.True(hostBounds.Right < portBounds.Left);
        Assert.False(popup.IsOpen);
        Assert.DoesNotContain("invalid", host.Classes);

        Assert.True(host.Focus());
        Assert.True(ok.Focus());
        Dispatcher.UIThread.RunJobs();
        fixture.Window.UpdateLayout();

        Assert.Equal(LocalizationService.Current.Get(TextKeys.AddressIsRequiredForInternetSource), message.Text);
        Assert.True(popup.IsOpen);
        Assert.Contains("invalid", host.Classes);
        Assert.Equal(Assert.IsAssignableFrom<ISolidColorBrush>(message.Foreground).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(host.BorderBrush).Color);
        Assert.False(popup.ShouldUseOverlayLayer);
        Assert.Equal(PlacementMode.Custom, popup.Placement);
        Assert.Equal(PopupPositionerConstraintAdjustment.None, popup.PlacementConstraintAdjustment);
        Assert.Equal(hostBounds, BoundsRelativeTo(host, fixture.Root));
        Assert.Equal(portBounds, BoundsRelativeTo(port, fixture.Root));
        Assert.Equal(pathBounds, BoundsRelativeTo(path, fixture.Root));

        Assert.True(host.Focus());
        fixture.ViewModel.InternetHost = "example.com";
        Dispatcher.UIThread.RunJobs();
        Assert.True(popup.IsOpen);
        Assert.True(ok.Focus());
        Dispatcher.UIThread.RunJobs();
        fixture.Window.UpdateLayout();

        Assert.False(popup.IsOpen);
        Assert.DoesNotContain("invalid", host.Classes);
        Assert.Equal(pathBounds, BoundsRelativeTo(path, fixture.Root));
    }

    [AvaloniaFact]
    public void TooltipSupportsFieldStatesWithoutMovingTheEditor()
    {
        var field = new LabeledInput { Label = "Host", Editor = new TextBox() };
        var window = new Window { Width = 180, Height = 110, Content = field };
        window.Show();
        try
        {
            window.UpdateLayout();
            var initialBounds = field.Editor.Bounds;
            field.Tooltip = "Enter the server host name or IP address before continuing with this connection.";
            Dispatcher.UIThread.RunJobs();

            var popup = field.FindControl<Popup>("FeedbackPopup")!;
            var message = field.FindControl<TextBlock>("FeedbackText")!;
            Assert.True(popup.IsOpen);
            Assert.Equal(field.Tooltip, message.Text);
            Assert.Equal(TextWrapping.NoWrap, message.TextWrapping);
            Assert.Equal(TextTrimming.None, message.TextTrimming);
            Assert.Equal(initialBounds, field.Editor.Bounds);

            var callout = field.FindControl<Border>("FeedbackCallout")!;
            Assert.Equal(LabeledTextBoxState.Normal, field.State);
            Assert.Contains("normal", callout.Classes);
            Assert.DoesNotContain("invalid", field.Editor.Classes);
            Assert.DoesNotContain("warning", field.Editor.Classes);
            var normalBackground = Assert.IsAssignableFrom<ISolidColorBrush>(callout.Background).Color;

            field.State = LabeledTextBoxState.Warning;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("warning", callout.Classes);
            Assert.Contains("warning", field.Editor.Classes);
            var warningBackground = Assert.IsAssignableFrom<ISolidColorBrush>(callout.Background).Color;
            Assert.NotEqual(normalBackground, warningBackground);

            field.State = LabeledTextBoxState.Error;
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain("warning", callout.Classes);
            Assert.DoesNotContain("warning", field.Editor.Classes);
            Assert.Contains("invalid", field.Editor.Classes);
            Assert.NotEqual(warningBackground, Assert.IsAssignableFrom<ISolidColorBrush>(callout.Background).Color);
            Assert.Equal(initialBounds, field.Editor.Bounds);

            field.IsVisible = false;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.False(popup.IsOpen);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SwitchingSourcesClearsErrorsAndEnterValidatesEveryFieldOnTheCurrentPage()
    {
        using var fixture = ShowWindow(AddToListSourceMode.Folder);
        var vm = fixture.ViewModel;
        var ok = FindButton(fixture.Root, UiKeys.Ok);

        Assert.True(ok.Focus());
        fixture.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(vm.FolderPathValidationMessage);
        Assert.False(vm.DialogAccepted);

        vm.SelectSourceCommand.Execute(nameof(AddToListSourceMode.TitleOnly));
        Dispatcher.UIThread.RunJobs();
        Assert.Null(vm.FolderPathValidationMessage);
        Assert.Null(vm.MediaNameValidationMessage);

        vm.SelectSourceCommand.Execute(nameof(AddToListSourceMode.Internet));
        Dispatcher.UIThread.RunJobs();
        Assert.Null(vm.InternetAddressValidationMessage);
        Assert.Null(vm.InternetCredentialsValidationMessage);
        Assert.True(ok.Focus());
        fixture.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(vm.InternetAddressValidationMessage);
        Assert.NotNull(vm.InternetCredentialsValidationMessage);
        Assert.False(vm.DialogAccepted);
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("lt")]
    public void InternetFormScrollsWhileTheActionsStayVisible(string cultureName)
    {
        var previousCulture = LocalizationService.Current.CurrentCulture;
        try
        {
            LocalizationService.Current.SetCulture(CultureInfo.GetCultureInfo(cultureName));
            using var fixture = ShowWindow(AddToListSourceMode.Internet);
            var viewer = fixture.Window.FindControl<ScrollViewer>("SourceFieldsScrollViewer")!;
            var ok = FindButton(fixture.Root, UiKeys.Ok);
            var actionsBefore = BoundsRelativeTo(ok, fixture.Root);
            viewer.Height = 160;
            fixture.Window.UpdateLayout();
            Assert.True(viewer.Extent.Height > viewer.Viewport.Height);

            var scrollBar = Assert.Single(viewer.GetVisualDescendants().OfType<ScrollBar>(),
                bar => bar.Orientation == Orientation.Vertical && bar.IsEffectivelyVisible);
            var mediaName = fixture.Window.FindControl<TextBox>("MediaNameTextBox")!;
            Assert.True(BoundsRelativeTo(scrollBar, fixture.Root).Left -
                BoundsRelativeTo(mediaName, fixture.Root).Right >= 8);

            viewer.Offset = new Vector(0, viewer.Extent.Height - viewer.Viewport.Height);
            Dispatcher.UIThread.RunJobs();
            Assert.True(viewer.Offset.Y > 0);
            Assert.Equal(actionsBefore, BoundsRelativeTo(ok, fixture.Root));
        }
        finally
        {
            LocalizationService.Current.SetCulture(previousCulture);
        }
    }

    [AvaloniaFact]
    public void InternetProtocolDropdown_RowsShareTheFieldInsetAndAlignWithIt()
    {
        // Issue #1030: the popup rows inherited the theme's 2 px item padding while the closed field
        // used the ComboBox padding, so the icon column jumped between the field and the open list.
        using var fixture = ShowWindow(AddToListSourceMode.Internet);
        var picker = fixture.Window.FindControl<ComboBox>("InternetProtocolComboBox")!;
        picker.IsDropDownOpen = true;
        fixture.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        Assert.True(Application.Current!.TryGetResource("SkyComboBoxContentPadding", null, out var token));
        var padding = Assert.IsType<Thickness>(token);
        var rows = picker.GetRealizedContainers().OfType<ComboBoxItem>().ToList();
        Assert.Equal(picker.ItemCount, rows.Count);
        var heading = Assert.Single(rows, row => !row.IsEnabled);
        Assert.Same(rows[0], heading);
        Assert.False(heading.Focusable);
        Assert.Equal(LocalizationService.Current.Get(UiKeys.InternetSourceNetworkProtocols),
            Assert.Single(heading.GetVisualDescendants().OfType<TextBlock>()).Text);

        var closedIcon = picker.GetVisualDescendants().OfType<PackIconControl>().Single();
        var closedLabel = closedIcon.GetVisualParent()!.GetVisualChildren().OfType<TextBlock>().Single();
        var fieldPresenter = closedIcon.FindAncestorOfType<ContentControl>()!;
        var fieldColumnSpan = LabelInset(closedIcon, closedLabel, fieldPresenter);

        // The closed field insets its content by the same token the rows use.
        Assert.Equal(padding.Left, fieldPresenter.Bounds.X, 1);
        Assert.Equal(padding.Top, fieldPresenter.Bounds.Y, 1);

        double? firstLabelLeft = null;
        foreach (var row in rows.Where(row => row.IsEnabled))
        {
            var icon = row.GetVisualDescendants().OfType<PackIconControl>().Single();
            var label = row.GetVisualDescendants().OfType<TextBlock>().Single();
            var labelLeft = label.TranslatePoint(default, row)!.Value.X;

            // One item padding around the icon and label; no row hugs its content.
            Assert.Equal(padding, row.Padding);
            Assert.Equal(16 + padding.Top + padding.Bottom, row.Bounds.Height, 1);

            // The icon column and the label column stay put inside every row, whichever glyph or
            // label width a protocol has, and land where the closed field already draws them.
            Assert.Equal(padding.Left, IconInset(icon, row), 1);
            Assert.Equal(fieldColumnSpan, LabelInset(icon, label, row), 1);

            firstLabelLeft ??= labelLeft;
            Assert.Equal(firstLabelLeft.Value, labelLeft, 1);

            // The glyph is vertically centred inside its padded row.
            Assert.Equal((row.Bounds.Height - 16) / 2, icon.TranslatePoint(default, row)!.Value.Y, 1);

            // The longest label still fits inside the row inset.
            var labelRight = label.TranslatePoint(new Point(label.Bounds.Width, 0), row)!.Value.X;
            Assert.True(labelRight <= row.Bounds.Width - padding.Right + 0.5,
                $"{label.Text}: label ends at {labelRight} inside the {row.Bounds.Width} px row.");
        }
    }

    [AvaloniaTheory]
    [InlineData(AddToListSourceMode.Media)]
    [InlineData(AddToListSourceMode.Folder)]
    [InlineData(AddToListSourceMode.Internet)]
    [InlineData(AddToListSourceMode.TitleOnly)]
    [InlineData(AddToListSourceMode.FromAccount)]
    public void NameBlock_LeavesGapAboveSourceFields(AddToListSourceMode mode)
    {
        // Issue #1189: the name/Location block used to end exactly where the source panel begins.
        using var fixture = ShowWindow(mode);
        var nameBlock = fixture.Window.FindControl<StackPanel>("NameLocationBlock")!;
        var source = fixture.Window.FindControl<Grid>("SourceDetailsPanel")!;

        var nameBounds = BoundsRelativeTo(nameBlock, fixture.Root);
        var sourceBounds = BoundsRelativeTo(source, fixture.Root);

        Assert.True(sourceBounds.Top - nameBounds.Bottom >= 3,
            $"{mode}: source fields touch the name block (gap {sourceBounds.Top - nameBounds.Bottom}).");
    }

    [AvaloniaFact]
    public void AccountSourceWithoutConnectedAccounts_KeepsMediaNameEditableAcrossSourceChanges()
    {
        using var fixture = ShowWindow(AddToListSourceMode.Folder);
        var mediaName = fixture.Window.FindControl<TextBox>("MediaNameTextBox")!;
        mediaName.Text = "Original name";

        fixture.ViewModel.SelectSourceCommand.Execute("FromAccount");
        Dispatcher.UIThread.RunJobs();

        Assert.True(fixture.ViewModel.ShowAccountEmptyState);
        Assert.True(mediaName.IsEffectivelyVisible);
        Assert.Equal("Original name", mediaName.Text);

        mediaName.Text = "Edited name";
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Edited name", fixture.ViewModel.MediaName);
        fixture.ViewModel.SelectSourceCommand.Execute("Folder");
        Dispatcher.UIThread.RunJobs();

        Assert.True(mediaName.IsEffectivelyVisible);
        Assert.Equal("Edited name", mediaName.Text);
    }

    [AvaloniaFact]
    public void InternetForm_ScrollsNameAndDestinationTogether()
    {
        using var fixture = ShowWindow(AddToListSourceMode.Internet);
        var viewer = fixture.Window.FindControl<ScrollViewer>("SourceFieldsScrollViewer")!;
        var name = fixture.Window.FindControl<StackPanel>("NameLocationBlock")!;
        var target = fixture.Window.FindControl<StackPanel>("TargetPlacementGroup")!;
        var actions = fixture.Window.FindControl<StackPanel>("DialogActions")!;
        viewer.Height = 120;
        fixture.Window.UpdateLayout();

        var nameTop = BoundsRelativeTo(name, fixture.Root).Top;
        var targetTop = BoundsRelativeTo(target, fixture.Root).Top;
        var actionTop = BoundsRelativeTo(actions, fixture.Root).Top;
        var scrollDistance = viewer.Extent.Height - viewer.Viewport.Height;
        Assert.True(scrollDistance > 0);

        viewer.Offset = new Vector(0, scrollDistance);
        fixture.Window.UpdateLayout();

        Assert.Equal(nameTop - viewer.Offset.Y, BoundsRelativeTo(name, fixture.Root).Top, 1);
        Assert.Equal(targetTop - viewer.Offset.Y, BoundsRelativeTo(target, fixture.Root).Top, 1);
        Assert.Equal(actionTop, BoundsRelativeTo(actions, fixture.Root).Top, 1);
        Assert.True(BoundsRelativeTo(target, fixture.Root).Bottom <= BoundsRelativeTo(viewer, fixture.Root).Bottom + 1);
    }

    [AvaloniaFact]
    public void InternetProtocolRow_HasLabelAndSharedFieldHeight()
    {
        // Issue #1189: the protocol row had no field label and the Paste URL button did not share
        // the 26 px field height of the ComboBox in the same row.
        using var fixture = ShowWindow(AddToListSourceMode.Internet);
        var combo = fixture.Window.FindControl<ComboBox>("InternetProtocolComboBox")!;
        var paste = fixture.Window.FindControl<Button>("PasteInternetUrlButton")!;

        Assert.Equal(26, combo.Bounds.Height, 1);
        Assert.Equal(26, paste.Bounds.Height, 1);

        var group = (StackPanel)((Grid)combo.Parent!).Parent!;
        var label = Assert.IsType<TextBlock>(group.Children[0]);
        Assert.Equal(LocalizationService.Current.Get(UiKeys.InternetProtocol), label.Text);

        var hostLabel = fixture.Root.GetVisualDescendants().OfType<TextBlock>().Single(text =>
            text.IsEffectivelyVisible && text.Text == LocalizationService.Current.Get(UiKeys.InternetHost));
        Assert.Equal(8, BoundsRelativeTo(hostLabel, fixture.Root).Top -
            BoundsRelativeTo(combo, fixture.Root).Bottom, 1);
    }

    [AvaloniaFact]
    public void SelectingProtocolAddsTheFieldsFromItsConnector()
    {
        var firstUi = new CustomConnectionUi("FTP");
        var secondUi = new CustomConnectionUi("WEBDAV");
        var registry = new RemoteCatalogProviderRegistry([
            RemoteCatalogProviderRegistry.Default.Get("ftp"),
            RemoteCatalogProviderRegistry.Default.Get("webdav"),
        ], [firstUi, secondUi]);
        using var fixture = ShowWindow(AddToListSourceMode.Internet, internetProviders: registry);
        var form = fixture.Root.GetVisualDescendants().OfType<RemoteConnectionForm>().Single();
        var fields = form.FindControl<ContentControl>("ProtocolFields")!;
        var actions = form.FindControl<ContentControl>("ProtocolActions")!;

        SelectAndAssert("ftp", firstUi);
        SelectAndAssert("webdav", secondUi);
        SelectAndAssert("ftp", firstUi);

        void SelectAndAssert(string scheme, CustomConnectionUi provider)
        {
            fixture.ViewModel.InternetProtocol = scheme;
            Assert.Same(provider.Form, fields.Content);
            Assert.Same(provider.Actions, actions.Content);
            Assert.Equal(scheme, provider.Form.DataContext);
            Assert.Same(form, fixture.Root.GetVisualDescendants().OfType<RemoteConnectionForm>().Single());
        }
    }

    private sealed class CustomConnectionUi(string scheme) : IRemoteConnectionUiCapability
    {
        public IReadOnlyCollection<string> Schemes { get; } = [scheme];
        public TextBlock Form { get; } = new() { Text = "Custom connection settings" };
        public Button Actions { get; } = new() { Content = "Connector action" };

        public object CreateConnectionActions(RemoteConnectionUiContext context) => Actions;

        public object CreateConnectionFields(RemoteConnectionUiContext context)
        {
            Form.DataContext = context.Scheme;
            return Form;
        }
    }

    [AvaloniaFact]
    public void ProtocolFieldsAndCheckUseEqualHeightsAndVerticalGaps()
    {
        var registry = new RemoteCatalogProviderRegistry(
            [RemoteCatalogProviderRegistry.Default.Get("ftp")], [new LayoutConnectionUi()]);
        using var fixture = ShowWindow(AddToListSourceMode.Internet, internetProviders: registry);
        fixture.ViewModel.InternetProtocol = "ftp";
        fixture.ViewModel.InternetCredentials.UseAnonymous = false;
        fixture.Window.UpdateLayout();

        var path = fixture.Root.GetVisualDescendants().OfType<TextBox>().Single(textBox =>
            AutomationProperties.GetName(textBox) == LocalizationService.Current.Get(UiKeys.InternetPath));
        var connection = fixture.Root.GetVisualDescendants().OfType<RemoteConnectionForm>().Single();
        var credentials = connection.GetVisualDescendants().OfType<RemoteCredentialsForm>().Single();
        var protocolFields = connection.FindControl<ContentControl>("ProtocolFields")!;
        var credentialFields = credentials.GetVisualDescendants().Concat(protocolFields.GetVisualDescendants()).OfType<Control>()
            .Where(control => control is TextBox or ComboBox && control.IsEffectivelyVisible)
            .Select(control => BoundsRelativeTo(control, fixture.Root))
            .OrderBy(bounds => bounds.Top)
            .ToArray();
        Assert.Equal(4, credentialFields.Length);

        var check = fixture.Root.GetVisualDescendants().OfType<Button>().Single(button =>
            button.IsEffectivelyVisible && Equals(button.Content, LocalizationService.Current.Get(UiKeys.CheckConnection)));
        var rows = new[] { BoundsRelativeTo(path, fixture.Root) }
            .Concat(credentialFields)
            .Append(BoundsRelativeTo(check, fixture.Root))
            .ToArray();

        Assert.All(rows, row => Assert.Equal(26, row.Height, 1));
        foreach (var (previous, next) in rows.Zip(rows.Skip(1)))
        {
            Assert.Equal(8, next.Top - previous.Bottom, 1);
        }
    }

    private sealed class LayoutConnectionUi : IRemoteConnectionUiCapability
    {
        public IReadOnlyCollection<string> Schemes { get; } = ["ftp"];

        public object CreateConnectionFields(RemoteConnectionUiContext context) =>
            new ComboBox { Classes = { "source-field" } };

        public object? CreateConnectionActions(RemoteConnectionUiContext context) => context.CreateStandardAction();
    }

    private static double IconInset(PackIconControl icon, Control container) =>
        icon.TranslatePoint(default, container)!.Value.X;

    private static double LabelInset(PackIconControl icon, TextBlock label, Control container) =>
        label.TranslatePoint(default, container)!.Value.X - IconInset(icon, container);

    [AvaloniaTheory]
    [InlineData(AddToListSourceMode.Media)]
    [InlineData(AddToListSourceMode.Folder)]
    [InlineData(AddToListSourceMode.Internet)]
    [InlineData(AddToListSourceMode.TitleOnly)]
    [InlineData(AddToListSourceMode.FromAccount)]
    [InlineData(AddToListSourceMode.CaptureSource)]
    public void SourceContent_StaysBetweenTheLocationPickerAndTheActionBar(AddToListSourceMode mode)
    {
        // Issue #942: the source panel used to sit in a fixed 6 px row and drew over the name/Location block.
        using var fixture = ShowWindow(mode);
        var sourceHost = fixture.Window.FindControl<Grid>("SourceDetailsPanel")!;
        var nameBlock = fixture.Window.FindControl<StackPanel>("NameLocationBlock")!;
        var viewer = fixture.Window.FindControl<ScrollViewer>("SourceFieldsScrollViewer")!;
        var visibleContent = mode == AddToListSourceMode.TitleOnly
            ? fixture.Window.FindControl<StackPanel>("TargetPlacementGroup")!
            : sourceHost.Children.OfType<Control>().Single(control => control.IsVisible);
        var ok = FindButton(fixture.Root, UiKeys.Ok);

        var contentBounds = BoundsRelativeTo(visibleContent, fixture.Root);
        var nameBounds = BoundsRelativeTo(nameBlock, fixture.Root);
        var viewerBounds = BoundsRelativeTo(viewer, fixture.Root);
        var okBounds = BoundsRelativeTo(ok, fixture.Root);

        // The name/Location block keeps the top of the form; the source fields start below it and
        // scroll inside their viewport instead of drawing over the block or the actions.
        Assert.True(contentBounds.Top >= nameBounds.Bottom - 0.5,
            $"{mode}: source content starts above the name/Location block ({contentBounds.Top} < {nameBounds.Bottom}).");
        Assert.True(viewerBounds.Bottom <= okBounds.Top + 0.5,
            $"{mode}: source content overlaps the action bar ({viewerBounds.Bottom} > {okBounds.Top}).");
        Assert.True(okBounds.Bottom <= fixture.Root.Bounds.Height + 1,
            $"{mode}: the action bar is clipped at {okBounds.Bottom}.");
    }

    [AvaloniaFact]
    public void DestinationDescription_SitsInsideTheSelectedFolderOption()
    {
        // Issue #1314: the destination is now the selected-folder option's second line instead of a
        // detached caption under both radios, and it follows the captured destination name.
        using var fixture = ShowWindow(AddToListSourceMode.Media);
        var viewModel = fixture.ViewModel;
        viewModel.SetTargetParent("folder-1", "Concerts");
        Dispatcher.UIThread.RunJobs();
        fixture.Window.UpdateLayout();

        var caption = fixture.Window.FindControl<TextBlock>("TargetParentDescriptionText")!;
        var owner = fixture.Root.GetVisualDescendants().OfType<RadioButton>()
            .Single(radio => string.Equals(radio.CommandParameter as string, "SelectedFolder", StringComparison.Ordinal));

        Assert.True(caption.IsEffectivelyVisible);
        Assert.Contains("Concerts", caption.Text, StringComparison.Ordinal);
        Assert.Contains(caption, owner.GetVisualDescendants());

        var captionBounds = BoundsRelativeTo(caption, fixture.Root);
        var ownerBounds = BoundsRelativeTo(owner, fixture.Root);
        Assert.True(captionBounds.Top >= ownerBounds.Top - 0.5 && captionBounds.Bottom <= ownerBounds.Bottom + 0.5,
            $"destination caption {captionBounds} escapes its option {ownerBounds}.");
        Assert.True(ownerBounds.Bottom <= BoundsRelativeTo(FindButton(fixture.Root, UiKeys.Ok), fixture.Root).Top + 0.5,
            "the selected-folder option must end above the action row.");

        viewModel.SetTargetParent("folder-2", "Jazz");
        Dispatcher.UIThread.RunJobs();
        fixture.Window.UpdateLayout();
        Assert.Contains("Jazz", caption.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void NewMediaChoice_HidesTheDestinationWithoutLeavingALineUnderTheRadios()
    {
        // Issue #1314: choosing "As new Media" must remove the destination entirely, with no stray
        // text left between the option group and the OK/Cancel row.
        using var fixture = ShowWindow(AddToListSourceMode.Media);
        var viewModel = fixture.ViewModel;
        viewModel.SetTargetParent("folder-1", "Concerts");
        Dispatcher.UIThread.RunJobs();

        var caption = fixture.Window.FindControl<TextBlock>("TargetParentDescriptionText")!;
        Assert.True(caption.IsEffectivelyVisible);

        viewModel.SelectTargetCommand.Execute("NewMedia");
        Dispatcher.UIThread.RunJobs();
        fixture.Window.UpdateLayout();

        Assert.False(caption.IsEffectivelyVisible);

        var groupBounds = BoundsRelativeTo(fixture.Window.FindControl<StackPanel>("TargetPlacementGroup")!, fixture.Root);
        var actionBounds = BoundsRelativeTo(fixture.Window.FindControl<StackPanel>("DialogActions")!, fixture.Root);

        var contentColumn = fixture.Window.FindControl<Grid>("ContentColumn")!;
        foreach (var text in contentColumn.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible))
        {
            var bounds = BoundsRelativeTo(text, fixture.Root);
            Assert.False(bounds.Top >= groupBounds.Bottom - 0.5 && bounds.Bottom <= actionBounds.Top + 0.5,
                $"'{text.Text}' still floats between the radios and the actions at {bounds}.");
        }
    }

    [AvaloniaFact]
    public async Task SelectingACameraStartsPreviewWithoutAClick()
    {
        var provider = new FakeCaptureProvider();
        using var fixture = ShowWindow(AddToListSourceMode.CaptureSource, provider);
        fixture.ViewModel.SelectedCaptureKind = CaptureKinds[1];

        var requested = await provider.PreviewRequested.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(CaptureDevices[0].Id, requested.Location);
    }

    [AvaloniaFact]
    public async Task StreamPickerOffersExamplesAndPreviewsATypedUrl()
    {
        var provider = new FakeCaptureProvider();
        using var fixture = ShowWindow(AddToListSourceMode.CaptureSource, provider);
        fixture.ViewModel.SelectedCaptureKind = CaptureKinds[2];
        Dispatcher.UIThread.RunJobs();

        var picker = fixture.Window.FindControl<AutoCompleteBox>("CaptureUrlInput")!;
        var panel = fixture.Window.FindControl<Border>("CapturePreviewPanel")!;
        Assert.Equal(provider.CaptureUrlExamples, picker.ItemsSource!.Cast<CaptureUrlOption>());
        Assert.InRange(picker.MaxDropDownHeight, 1, 250);
        Assert.True(panel.IsVisible);
        Assert.Equal(Colors.Black, Assert.IsAssignableFrom<ISolidColorBrush>(panel.Background).Color);
        Assert.Null(fixture.Window.FindControl<Image>("CapturePreviewImage")!.Source);

        const string customUrl = "https://example.com/my-stream";
        picker.SetCurrentValue(AutoCompleteBox.TextProperty, customUrl);
        var requested = await provider.PreviewRequested.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(customUrl, requested.Location);
    }

    [AvaloniaFact]
    public async Task SelectingANamedStreamStartsPreviewWithItsUrl()
    {
        var provider = new FakeCaptureProvider();
        using var fixture = ShowWindow(AddToListSourceMode.CaptureSource, provider);
        fixture.ViewModel.SelectedCaptureKind = CaptureKinds[2];
        Dispatcher.UIThread.RunJobs();

        var picker = fixture.Window.FindControl<AutoCompleteBox>("CaptureUrlInput")!;
        var camera = Assert.Single(provider.CaptureUrlExamples);
        Assert.True(picker.ItemFilter!("road", camera));
        picker.SelectedItem = camera;
        var requested = await provider.PreviewRequested.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(camera.Url, requested.Location);
    }

    private static AddToListFixture ShowWindow(
        AddToListSourceMode initialMode,
        FakeCaptureProvider? provider = null,
        RemoteCatalogProviderRegistry? internetProviders = null)
    {
        var viewModel = new AddToListDialogViewModel(new FakeDriveProvider(), initialMode,
            captureProviders: [provider ?? new FakeCaptureProvider()], internetProviders: internetProviders);
        var window = new AddToListWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return new AddToListFixture(window, viewModel, (Control)window.Content!);
    }

    private static Button FindButton(Visual root, string key)
    {
        var label = LocalizationService.Current.Get(key);
        return root.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label));
    }

    private static Rect BoundsRelativeTo(Visual visual, Visual ancestor)
    {
        var origin = visual.TranslatePoint(default, ancestor)!.Value;
        return new Rect(origin, visual.Bounds.Size);
    }

    private static double MeasureWrappedText(string text, double maxWidth)
    {
        var layout = new TextLayout(
            text,
            new Typeface("Segoe UI"),
            11,
            Brushes.Black,
            TextAlignment.Left,
            TextWrapping.Wrap,
            TextTrimming.None,
            flowDirection: FlowDirection.LeftToRight,
            maxWidth: maxWidth,
            maxHeight: double.PositiveInfinity);
        return layout.Height;
    }

    private sealed class AddToListFixture(AddToListWindow window, AddToListDialogViewModel viewModel, Control root) : IDisposable
    {
        public AddToListWindow Window { get; } = window;

        public AddToListDialogViewModel ViewModel { get; } = viewModel;

        public Control Root { get; } = root;

        public void Dispose()
        {
            Window.Close();
            ViewModel.Dispose();
        }
    }
}
