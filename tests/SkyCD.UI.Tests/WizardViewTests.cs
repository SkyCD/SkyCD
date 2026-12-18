using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.UI.Controls.Wizards;
using SkyCD.UI.Controls.Wizards.Exceptions;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using SkyCD.UI.Tests.Fixtures;
using Xunit;

namespace SkyCD.UI.Tests;

/// <summary>Issue #2603: the shared wizard hosts pages that own their art, header and content.</summary>
public sealed class WizardViewTests
{
    [AvaloniaFact]
    public void CurrentPage_ShowsItsArtOverlayHeaderAndContent()
    {
        var art = NewArt();
        var overlay = new Border();
        var header = new TextBlock { Text = "Welcome" };
        var content = new TextBox();
        using var host = NewHost();
        var view = host.View;
        view.Pages.Add(new WizardPage { Image = art, ImageOverlay = overlay, Header = header, Content = content });
        host.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            Assert.True(view.FindControl<Border>("ArtPanel")!.IsVisible);
            Assert.Same(art, view.FindControl<Image>("ArtImage")!.Source);
            Assert.Same(overlay, view.FindControl<ContentControl>("ArtOverlayHost")!.Content);
            Assert.Same(header, view.FindControl<ContentControl>("HeaderHost")!.Content);
            Assert.Same(content, view.FindControl<ContentControl>("ContentHost")!.Content);
            Assert.True(view.FindControl<ContentControl>("HeaderHost")!.IsVisible);
        }
        finally
        {
            host.Close();
        }
    }

    [AvaloniaFact]
    public void PageWithoutArt_HidesTheLeftPanel()
    {
        using var host = NewHost();
        var view = host.View;
        view.Pages.Add(new WizardPage { Content = new TextBlock { Text = "No art here" } });
        host.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            var panel = view.FindControl<Border>("ArtPanel")!;
            Assert.False(panel.IsVisible);
            Assert.Equal(0, panel.Bounds.Width);
            Assert.False(view.FindControl<ContentControl>("HeaderHost")!.IsVisible);
        }
        finally
        {
            host.Close();
        }
    }

    [AvaloniaFact]
    public void NextAndBack_WalkThePagesAndRememberWhereTheyCameFrom()
    {
        var first = new WizardPage { Step = "first", Content = new TextBlock { Text = "one" } };
        var second = new WizardPage { Step = "second", Content = new TextBlock { Text = "two" } };
        using var host = NewHost();
        var view = host.View;
        view.Pages.AddRange([first, second]);
        host.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var next = view.FindControl<Button>("NextButton")!;
            var back = view.FindControl<Button>("BackButton")!;

            Assert.Same(first, view.CurrentPage);
            Assert.Equal("first", view.CurrentStep);
            Assert.False(back.IsEnabled);

            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(second, view.CurrentPage);
            Assert.True(back.IsEnabled);
            Assert.Same(second.Content, view.FindControl<ContentControl>("ContentHost")!.Content);

            back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(first, view.CurrentPage);
            Assert.False(back.IsEnabled);
        }
        finally
        {
            host.Close();
        }
    }

    [AvaloniaFact]
    public void NextStep_SkipsPagesAndCanBeRetargetedWhileNavigating()
    {
        var intro = new WizardPage { Step = "intro", NextStep = "summary" };
        var details = new WizardPage { Step = "details" };
        var summary = new WizardPage { Step = "summary" };
        using var host = NewHost();
        var view = host.View;
        view.Pages.AddRange([intro, details, summary]);
        host.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var next = view.FindControl<Button>("NextButton")!;

            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(summary, view.CurrentPage);

            // The step is an ordinary property, so a view model can reroute the flow at runtime.
            intro.NextStep = "details";
            view.GoToPage(intro);
            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(details, view.CurrentPage);

            view.GoToStep("intro");
            Assert.Same(intro, view.CurrentPage);
        }
        finally
        {
            host.Close();
        }
    }

    [AvaloniaFact]
    public void UnknownNextStep_ReportsTheMissingStep()
    {
        using var host = NewHost();
        var view = host.View;
        view.Pages.Add(new WizardPage { Step = "intro", NextStep = "nowhere" });
        host.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var next = view.FindControl<Button>("NextButton")!;

            var error = Assert.ThrowsAny<Exception>(() => next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));

            // Routed event handlers run through reflection, which wraps the failure.
            Assert.Equal("nowhere", Assert.IsType<WizardStepNotFoundException>(error.InnerException ?? error).Step);
        }
        finally
        {
            host.Close();
        }
    }

    [AvaloniaFact]
    public void Navigating_CanRefuseOrReplaceTheTargetPage()
    {
        var intro = new WizardPage { Step = "intro" };
        var details = new WizardPage { Step = "details" };
        var summary = new WizardPage { Step = "summary" };
        using var host = NewHost();
        var view = host.View;
        view.Pages.AddRange([intro, details, summary]);
        host.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var next = view.FindControl<Button>("NextButton")!;

            EventHandler<WizardNavigatingEventArgs> refuse = (_, args) => args.Cancel = true;
            view.Navigating += refuse;
            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(intro, view.CurrentPage);

            view.Navigating -= refuse;
            view.Navigating += (_, args) => args.TargetPage = summary;
            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(summary, view.CurrentPage);
        }
        finally
        {
            host.Close();
        }
    }

    [AvaloniaFact]
    public void Page_RenamesTheNavigationButtonsForItsStep()
    {
        using var host = NewHost();
        var view = host.View;
        view.Pages.Add(new WizardPage { Step = "output", NextButtonText = "Split", BackButtonText = "Return" });
        view.Pages.Add(new WizardPage { Step = "summary" });
        host.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var next = view.FindControl<Button>("NextButton")!;
            var cancel = view.FindControl<Button>("CancelButton")!;

            Assert.Equal("Split", next.Content);
            Assert.Equal("Return", view.FindControl<Button>("BackButton")!.Content);
            Assert.Equal(LocalizationService.Current.Get(UiKeys.Cancel), cancel.Content);

            // The step that ends the flow offers Close instead.
            view.GoToStep("summary");
            Assert.Equal(LocalizationService.Current.Get(UiKeys.Next), next.Content);
            Assert.Equal(LocalizationService.Current.Get(UiKeys.Close), cancel.Content);
        }
        finally
        {
            host.Close();
        }
    }

    [AvaloniaFact]
    public void ProgressPage_ReportsTitleStatusAndBarWithoutNavigation()
    {
        var progress = new WizardProgressPage { Step = "progress", Title = "Splitting", Value = 40 };
        using var host = NewHost();
        var view = host.View;
        view.Pages.Add(new WizardPage { Step = "output" });
        view.Pages.Add(progress);
        host.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            view.GoToStep("progress");
            Dispatcher.UIThread.RunJobs();

            Assert.False(view.FindControl<Button>("BackButton")!.IsVisible);
            Assert.False(view.FindControl<Button>("NextButton")!.IsVisible);

            var bar = view.GetSelfAndVisualDescendants().OfType<ProgressBar>().Single();
            Assert.Equal(40, bar.Value);
            Assert.Equal(100, bar.Maximum);
            Assert.False(bar.IsIndeterminate);

            var title = view.GetSelfAndVisualDescendants().OfType<TextBlock>()
                .Single(text => text.Classes.Contains("h1"));
            Assert.Equal("Splitting", title.Text);

            var status = StatusOf(progress);
            Assert.False(status.IsVisible);

            progress.StatusText = "Halfway there";
            progress.IsIndeterminate = true;
            Dispatcher.UIThread.RunJobs();

            Assert.True(bar.IsIndeterminate);
            Assert.Equal("Halfway there", status.Text);
            Assert.True(status.IsVisible);
        }
        finally
        {
            host.Close();
        }
    }

    [AvaloniaFact]
    public void LastPage_FinishesTheWizardOnNext()
    {
        using var host = NewHost();
        var view = host.View;
        view.Pages.Add(new WizardPage { Step = "intro" });
        view.Pages.Add(new WizardPage { Step = "summary" });
        host.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            view.GoToStep("summary");
            var next = view.FindControl<Button>("NextButton")!;

            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.False(host.IsVisible);
        }
        finally
        {
            host.Close();
        }
    }

    [AvaloniaFact]
    public void Cancel_ClosesTheHostingWindow()
    {
        using var host = NewHost();
        host.View.Pages.Add(new WizardPage { Step = "intro" });
        host.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            host.View.FindControl<Button>("CancelButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.False(host.IsVisible);
        }
        finally
        {
            host.Close();
        }
    }

    [AvaloniaFact]
    public void Wizard_CanBeDeclaredEntirelyInXaml()
    {
        var window = new SampleWizardWindow();
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(3, window.Pages.Count);
            Assert.Equal(new[] { "intro", "fill", "progress" }, window.Pages.Select(page => page.Step));
            Assert.Same(window.Pages[0], window.CurrentPage);
            Assert.IsType<WizardView>(window.Content);
            Assert.NotNull(Part<Border>(window, "NavigationBar"));
            Assert.NotNull(Part<ScrollViewer>(window, "PageScroll"));
            Assert.NotNull(Part<ContentControl>(window, "HeaderHost")!.Content);
            Assert.Equal("Hello!", Part<TextBlock>(window, "IntroHeading")!.Text);

            Part<Button>(window, "NextButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Same(window.Pages[1], window.CurrentPage);
            Assert.Equal("Fill", Part<Button>(window, "NextButton")!.Content);
            Assert.NotNull(Part<Border>(window, "FillOverlay"));
            Assert.IsType<WizardProgressPage>(window.FindPage("progress"));
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// A derived window replaces the name scope with the one from its own markup, so the chrome is
    /// located through the visual tree the same way a screen reader would.
    /// </summary>
    private static T? Part<T>(Window window, string name)
        where T : Control =>
        window.GetSelfAndVisualDescendants().OfType<T>().FirstOrDefault(control => control.Name == name);

    private static TextBlock StatusOf(WizardProgressPage page) =>
        ((Panel)page.Content!).Children.OfType<TextBlock>().ElementAt(1);

    private static WriteableBitmap NewArt() =>
        new(new PixelSize(4, 4), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);

    private sealed class ViewHost : Window, IDisposable
    {
        public ViewHost() => Content = View;

        public WizardView View { get; } = new();

        public void Dispose()
        {
            if (IsVisible)
            {
                Close();
            }
        }
    }

    private static ViewHost NewHost() => new();
}
