using System.ComponentModel;

namespace SkyCD.UI.Controls.Wizards;

/// <summary>Raised before the wizard moves, so a handler can refuse the move or redirect it.</summary>
public sealed class WizardNavigatingEventArgs : CancelEventArgs
{
    public WizardNavigatingEventArgs(WizardPage? currentPage, WizardPage targetPage, WizardNavigationDirection direction)
    {
        CurrentPage = currentPage;
        TargetPage = targetPage;
        Direction = direction;
    }

    public WizardPage? CurrentPage { get; }

    public WizardPage TargetPage { get; set; }

    public WizardNavigationDirection Direction { get; }
}
