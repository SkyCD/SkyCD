using System;

namespace SkyCD.UI.Controls.Wizards;

/// <summary>Step identifier a wizard page declares as its successor but no page provides.</summary>
public sealed class WizardStepNotFoundException : Exception
{
    public WizardStepNotFoundException(string step)
        : base($"The wizard has no page with the step '{step}'.") => Step = step;

    public string Step { get; }
}
