using SkyCD.SDK.UI.Toolbars;

namespace SkyCD.Presentation.Toolbars;

internal interface IBuiltInToolbarButton : IToolbarButton
{
    bool CanExecute { get; }
    string Category { get; }
    bool IsChecked => false;
    bool IsToggle => false;
}
