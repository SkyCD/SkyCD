using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public sealed partial class RuntimeInstallationRow(RuntimeRowViewModel runtime, bool isLocal, bool isPlaceholder = false) : ObservableObject
{
    public RuntimeRowViewModel Runtime { get; } = runtime;
    public bool IsLocal { get; } = isLocal;
    public bool IsPlaceholder { get; } = isPlaceholder;
    public bool IsSystem => !IsLocal && !IsPlaceholder;
    public string? SelectionPath => IsSystem ? Path : null;
    public string? GroupName => IsPlaceholder ? null : Runtime.Name;
    public string Name => IsPlaceholder ? string.Empty :
        LocalizationService.Current.Get(IsLocal ? AppUiKeys.RuntimeLocal : AppUiKeys.RuntimeSystem);
    public ICommand SelectCommand => IsLocal ? Runtime.UseLocalCommand : Runtime.UseSystemCommand;

    public bool ShowMissingVersion => IsLocal && Version.Length == 0 && !ShowInstallProgress;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMissingVersion))]
    private bool showInstallProgress;
    [ObservableProperty] private bool showLocalActions;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMissingVersion))]
    private string version = string.Empty;
    [ObservableProperty] private string? path;
    [ObservableProperty] private string? validationMessage;
    [ObservableProperty] private bool isActive;

    internal void RefreshSelection(bool active)
    {
        if (IsActive == active)
            OnPropertyChanged(nameof(IsActive));
        else
            IsActive = active;
    }
}
