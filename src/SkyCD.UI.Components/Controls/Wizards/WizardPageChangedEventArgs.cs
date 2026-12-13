using System;

namespace SkyCD.UI.Controls.Wizards;

/// <summary>Raised after the wizard starts showing another page.</summary>
public sealed class WizardPageChangedEventArgs : EventArgs
{
    public WizardPageChangedEventArgs(WizardPage? previousPage, WizardPage? page)
    {
        PreviousPage = previousPage;
        Page = page;
    }

    public WizardPage? PreviousPage { get; }

    public WizardPage? Page { get; }
}
