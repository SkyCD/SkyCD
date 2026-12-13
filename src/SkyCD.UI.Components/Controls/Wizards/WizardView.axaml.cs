using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SkyCD.UI.Localization;

namespace SkyCD.UI.Controls.Wizards;

/// <summary>Installer-style wizard chrome that walks through <see cref="WizardPage"/> steps.</summary>
/// <remarks>
/// Pages are declared as the view content. The left panel shows the current page image with its
/// overlay, the right panel shows the page header above its content, and the navigation bar below
/// owns Back, Next and Cancel. Cancel, and Next on the last page, close the hosting window unless
/// its <c>Closing</c> event refuses. Use <see cref="WizardWindow"/> for a ready-made dialog.
/// </remarks>
public partial class WizardView : UserControl
{
    public static readonly StyledProperty<WizardPage?> CurrentPageProperty =
        AvaloniaProperty.Register<WizardView, WizardPage?>(nameof(CurrentPage));

    private readonly List<WizardPage> history = new();

    public WizardView()
    {
        InitializeComponent();
        Pages.CollectionChanged += OnPagesChanged;
    }

    /// <summary>Steps of the wizard; this is also the markup content property.</summary>
    [Avalonia.Metadata.Content]
    public AvaloniaList<WizardPage> Pages { get; } = new();

    public WizardPage? CurrentPage
    {
        get => GetValue(CurrentPageProperty);
        set => SetValue(CurrentPageProperty, value);
    }

    public string? CurrentStep => CurrentPage is { } page ? StepOf(page) : null;

    /// <summary>Raised before the user moves to another page; cancel it or replace the target.</summary>
    public event EventHandler<WizardNavigatingEventArgs>? Navigating;

    /// <summary>Raised after another page became current.</summary>
    public event EventHandler<WizardPageChangedEventArgs>? PageChanged;

    public WizardPage? FindPage(string step)
    {
        for (var index = 0; index < Pages.Count; index++)
        {
            if (string.Equals(StepOf(Pages[index]), step, StringComparison.Ordinal))
            {
                return Pages[index];
            }
        }

        return null;
    }

    /// <summary>Shows the page registered for a step without raising <see cref="Navigating"/>.</summary>
    public void GoToStep(string step) => GoToPage(ResolveStep(step));

    public void GoToPage(WizardPage page)
    {
        if (CurrentPage is { } current && !ReferenceEquals(current, page))
        {
            history.Add(current);
        }

        CurrentPage = page;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == CurrentPageProperty)
        {
            ApplyPage(change.OldValue as WizardPage, change.NewValue as WizardPage);
        }
    }

    private void OnPagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (CurrentPage is { } current)
        {
            if (!Pages.Contains(current))
            {
                CurrentPage = Pages.Count > 0 ? Pages[0] : null;
                return;
            }

            ApplyNavigation();
            return;
        }

        if (Pages.Count > 0)
        {
            CurrentPage = Pages[0];
        }
    }

    private void ApplyPage(WizardPage? previousPage, WizardPage? page)
    {
        if (previousPage is not null)
        {
            previousPage.PropertyChanged -= OnCurrentPagePropertyChanged;
        }

        if (page is not null)
        {
            page.PropertyChanged += OnCurrentPagePropertyChanged;
        }

        PageScroll.Offset = default;
        HeaderHost.Content = page?.Header;
        HeaderHost.IsVisible = page?.Header is not null;
        ContentHost.Content = page?.Content;
        ArtImage.Source = page?.Image;
        ArtOverlayHost.Content = page?.ImageOverlay;
        UpdateArtVisibility();
        ApplyNavigation();
        FocusPage(page);

        PageChanged?.Invoke(this, new WizardPageChangedEventArgs(previousPage, page));
    }

    // A page keeps working while it is shown, and markup fills its slots after it joins the
    // collection, so the chrome follows the current page instead of being read once.
    private void OnCurrentPagePropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (CurrentPage is not { } page || !ReferenceEquals(sender, page))
        {
            return;
        }

        if (e.Property == WizardPage.HeaderProperty)
        {
            HeaderHost.Content = page.Header;
            HeaderHost.IsVisible = page.Header is not null;
        }
        else if (e.Property == ContentControl.ContentProperty)
        {
            ContentHost.Content = page.Content;
        }
        else if (e.Property == WizardPage.ImageProperty)
        {
            ArtImage.Source = page.Image;
            UpdateArtVisibility();
        }
        else if (e.Property == WizardPage.ImageOverlayProperty)
        {
            ArtOverlayHost.Content = page.ImageOverlay;
            UpdateArtVisibility();
        }
        else
        {
            ApplyNavigation();
        }
    }

    private void UpdateArtVisibility()
    {
        var page = CurrentPage;
        ArtPanel.IsVisible = page?.Image is not null || page?.ImageOverlay is not null;
    }

    private void ApplyNavigation()
    {
        var page = CurrentPage;
        BackButton.IsVisible = page?.ShowBackButton == true;
        BackButton.IsEnabled = history.Count > 0;
        BackButton.Content = page?.BackButtonText is { Length: > 0 } back ? back : Text(UiKeys.Back);
        NextButton.IsVisible = page?.ShowNextButton == true;
        NextButton.Content = page?.NextButtonText is { Length: > 0 } next ? next : Text(UiKeys.Next);
        CancelButton.Content = Text(TryNextOf(page, out _) ? UiKeys.Cancel : UiKeys.Close);
    }

    private void OnNextClick(object? sender, RoutedEventArgs e)
    {
        if (NextOf(CurrentPage) is not { } target)
        {
            CloseHost();
            return;
        }

        var args = new WizardNavigatingEventArgs(CurrentPage, target, WizardNavigationDirection.Forward);
        Navigating?.Invoke(this, args);
        if (args.Cancel)
        {
            return;
        }

        if (CurrentPage is { } current)
        {
            history.Add(current);
        }

        CurrentPage = args.TargetPage;
    }

    private void OnBackClick(object? sender, RoutedEventArgs e)
    {
        if (history.Count == 0)
        {
            return;
        }

        var args = new WizardNavigatingEventArgs(CurrentPage, history[^1], WizardNavigationDirection.Backward);
        Navigating?.Invoke(this, args);
        if (args.Cancel)
        {
            return;
        }

        history.RemoveAt(history.Count - 1);
        CurrentPage = args.TargetPage;
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => CloseHost();

    private void CloseHost()
    {
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            window.Close();
        }
    }

    private WizardPage? NextOf(WizardPage? page)
    {
        if (page?.NextStep is { Length: > 0 } step && FindPage(step) is null)
        {
            throw new WizardStepNotFoundException(step);
        }

        TryNextOf(page, out var next);
        return next;
    }

    // Pages may declare a successor before it is added, so the button labels resolve without throwing.
    private bool TryNextOf(WizardPage? page, out WizardPage? next)
    {
        next = null;
        if (page is null)
        {
            return false;
        }

        if (page.NextStep is { Length: > 0 } step)
        {
            next = FindPage(step);
            return next is not null;
        }

        var index = Pages.IndexOf(page);
        if (index >= 0 && index + 1 < Pages.Count)
        {
            next = Pages[index + 1];
            return true;
        }

        return false;
    }

    private WizardPage ResolveStep(string step) =>
        FindPage(step) ?? throw new WizardStepNotFoundException(step);

    private string StepOf(WizardPage page) =>
        page.Step ?? (Pages.IndexOf(page) + 1).ToString(CultureInfo.InvariantCulture);

    private static void FocusPage(WizardPage? page)
    {
        var root = page?.Content as Visual ?? page?.Header as Visual;
        if (root is null)
        {
            return;
        }

        foreach (var visual in root.GetSelfAndVisualDescendants())
        {
            if (visual is Control { Focusable: true, IsEnabled: true, IsVisible: true } target)
            {
                target.Focus();
                return;
            }
        }
    }

    private static string Text(string key) => LocalizationService.Current.Get(key);
}
