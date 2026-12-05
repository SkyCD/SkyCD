using CommunityToolkit.Mvvm.ComponentModel;

namespace SkyCD.Presentation.ViewModels;

/// <summary>One editable alternate volume source path in the source paths dialog.</summary>
public sealed partial class SourcePathRowViewModel : ObservableObject
{
    [ObservableProperty] private string path = string.Empty;
}
