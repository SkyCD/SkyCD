using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public sealed partial class RuntimeInstallationRow(RuntimeRowViewModel runtime, bool isLocal) : ObservableObject
{
    public RuntimeRowViewModel Runtime { get; } = runtime;
    public bool IsLocal { get; } = isLocal;
    public string Name => LocalizationService.Current.Get(IsLocal ? AppUiKeys.RuntimeLocal : AppUiKeys.RuntimeSystem);
    public ICommand SelectCommand => IsLocal ? Runtime.UseLocalCommand : Runtime.UseSystemCommand;

    [ObservableProperty] private string version = string.Empty;
    [ObservableProperty] private string? path;
    [ObservableProperty] private bool isActive;
}
