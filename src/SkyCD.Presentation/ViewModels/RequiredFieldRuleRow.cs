using CommunityToolkit.Mvvm.ComponentModel;

namespace SkyCD.Presentation.ViewModels;

public sealed partial class RequiredFieldRuleRow : ObservableObject
{
    public string FileType { get; set; } = string.Empty;

    public string FieldNames { get; set; } = string.Empty;

    [ObservableProperty] private string? fileTypeValidationMessage;

    [ObservableProperty] private string? fieldNamesValidationMessage;
}
