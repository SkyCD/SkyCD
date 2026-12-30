using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;

namespace SkyCD.App.Views;

internal sealed class RuleEditorField : AvaloniaObject
{
    public static readonly AttachedProperty<string?> ValidationMessageProperty =
        AvaloniaProperty.RegisterAttached<RuleEditorField, Control, string?>("ValidationMessage");

    static RuleEditorField()
    {
        ValidationMessageProperty.Changed.AddClassHandler<Control>((field, _) =>
        {
            var message = GetValidationMessage(field);
            field.Classes.Set("invalid", !string.IsNullOrEmpty(message));
            ToolTip.SetTip(field, message);
            AutomationProperties.SetHelpText(field, message);
        });
    }

    public static string? GetValidationMessage(Control field) => field.GetValue(ValidationMessageProperty);

    public static void SetValidationMessage(Control field, string? value) =>
        field.SetValue(ValidationMessageProperty, value);
}
