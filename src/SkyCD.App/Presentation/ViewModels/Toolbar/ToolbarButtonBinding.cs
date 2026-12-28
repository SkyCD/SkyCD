using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using SkyCD.SDK.UI.Toolbars;

namespace SkyCD.Presentation.ViewModels;

internal sealed class ToolbarButtonBinding(IToolbarButton button, IAsyncRelayCommand command, bool isToggle) : ObservableObject
{
    private bool isChecked;

    public IToolbarButton Button => button;
    public IAsyncRelayCommand Command => command;
    public bool IsToggle => isToggle;

    public bool IsChecked
    {
        get => isChecked;
        set => SetProperty(ref isChecked, value);
    }
}
