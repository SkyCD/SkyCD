using System;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Platform;

namespace SkyCD.UI.Controls.Wizards;

/// <summary>Dialog window hosting a <see cref="WizardView"/>.</summary>
/// <remarks>
/// The window carries no markup of its own, so a derived <c>x:Class</c> window can declare its
/// pages as content without hiding a generated initializer:
/// <code>
/// &lt;wizards:WizardWindow x:Class="MyDialog"&gt;
///     &lt;wizards:WizardPage Step="intro"&gt;...&lt;/wizards:WizardPage&gt;
/// &lt;/wizards:WizardWindow&gt;
/// </code>
/// Embed <see cref="WizardView"/> directly instead when the wizard lives inside another surface.
/// </remarks>
public class WizardWindow : Window
{
    public WizardWindow()
    {
        Width = 620;
        Height = 440;
        MinWidth = 480;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        CanMinimize = false;
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://SkyCD.UI/Assets/skycd.ico")));
        Content = Wizard;
    }

    /// <summary>The wizard filling this window.</summary>
    public WizardView Wizard { get; } = new();

    /// <summary>Steps of the wizard; this is also the markup content property.</summary>
    [Avalonia.Metadata.Content]
    public AvaloniaList<WizardPage> Pages => Wizard.Pages;

    public WizardPage? CurrentPage
    {
        get => Wizard.CurrentPage;
        set => Wizard.CurrentPage = value;
    }

    public string? CurrentStep => Wizard.CurrentStep;

    /// <summary>Raised before the user moves to another page; cancel it or replace the target.</summary>
    public event EventHandler<WizardNavigatingEventArgs>? Navigating
    {
        add => Wizard.Navigating += value;
        remove => Wizard.Navigating -= value;
    }

    /// <summary>Raised after another page became current.</summary>
    public event EventHandler<WizardPageChangedEventArgs>? PageChanged
    {
        add => Wizard.PageChanged += value;
        remove => Wizard.PageChanged -= value;
    }

    public WizardPage? FindPage(string step) => Wizard.FindPage(step);

    /// <summary>Shows the page registered for a step without raising <see cref="Navigating"/>.</summary>
    public void GoToStep(string step) => Wizard.GoToStep(step);

    public void GoToPage(WizardPage page) => Wizard.GoToPage(page);
}
