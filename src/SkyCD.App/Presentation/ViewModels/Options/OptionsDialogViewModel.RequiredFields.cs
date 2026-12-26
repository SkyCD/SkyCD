using SkyCD.Presentation.Localization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Documents;
using SkyCD.Presentation.MediaCache;
using SkyCD.UI.Localization;

namespace SkyCD.Presentation.ViewModels;

public partial class OptionsDialogViewModel
{
    private const string RequiredFieldsCategoryId = "required-fields";

    public ObservableCollection<RequiredFieldRuleRow> RequiredFieldRows { get; } = [];

    [ObservableProperty]
    private RequiredFieldRuleRow? selectedRequiredFieldRow;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRequiredFieldError))]
    private string requiredFieldError = string.Empty;

    public bool ShowRequiredFieldError => RequiredFieldError.Length > 0;

    public bool ShowRequiredFieldsSection =>
        CurrentCategory.Id == RequiredFieldsCategoryId && IsCurrentCategoryVisibleInSearch;

    public void SetRequiredFieldRules(IEnumerable<RequiredFieldRuleDocument>? saved)
    {
        RequiredFieldRows.Clear();
        foreach (var rule in saved ?? RequiredFieldRules.CreateDefaults())
        {
            RequiredFieldRows.Add(CreateRequiredFieldRow(rule.FileType, rule.Fields));
        }

        SelectedRequiredFieldRow = RequiredFieldRows.FirstOrDefault();
        RequiredFieldError = string.Empty;
    }

    public List<RequiredFieldRuleDocument> GetRequiredFieldRules() => RequiredFieldRows.Select(row =>
        new RequiredFieldRuleDocument
        {
            FileType = RequiredFieldRules.NormalizeFileType(row.FileType) ?? row.FileType.Trim(),
            Fields = [.. row.SelectedFieldNames]
        }).ToList();

    [RelayCommand]
    private void AddRequiredFieldRule()
    {
        var row = CreateRequiredFieldRow(string.Empty, []);
        RequiredFieldRows.Add(row);
        SelectedRequiredFieldRow = row;
    }

    [RelayCommand]
    private async Task RemoveRequiredFieldRuleAsync(RequiredFieldRuleRow row)
    {
        if (!await ConfirmRemoveAsync(LocalizationService.Current.Format(
                TextKeys.RemoveRequiredFieldRuleConfirm, row.FileType)))
        {
            return;
        }

        RequiredFieldRows.Remove(row);
    }

    [RelayCommand]
    private void ResetRequiredFieldRules() => SetRequiredFieldRules(null);

    /// <summary>
    /// Names the editor offers: the property names the application knows plus the custom properties defined in
    /// the dialog. Custom properties live on another page, so the choices are refreshed when this page opens.
    /// </summary>
    private IReadOnlyList<string> AvailableRequiredFieldNames =>
        RequiredFieldRules.EditableFieldChoices(CustomProperties.Select(property => property.Name));

    private RequiredFieldRuleRow CreateRequiredFieldRow(string fileType, IEnumerable<string> fields)
    {
        var row = new RequiredFieldRuleRow { FileType = fileType };
        row.ConfigureFields(AvailableRequiredFieldNames, fields);
        return row;
    }

    /// <summary>Rebuilds the choices of every rule, keeping the fields each rule already requires.</summary>
    private void RefreshRequiredFieldOptions()
    {
        var available = AvailableRequiredFieldNames;
        foreach (var row in RequiredFieldRows)
        {
            row.ConfigureFields(available, row.SelectedFieldNames);
        }
    }

    public void ValidateRequiredFieldType(RequiredFieldRuleRow row)
    {
        var type = RequiredFieldRules.NormalizeFileType(row.FileType);
        row.FileTypeValidationMessage = type is null || RequiredFieldRows.Any(other =>
            other != row && string.Equals(type, RequiredFieldRules.NormalizeFileType(other.FileType),
                StringComparison.OrdinalIgnoreCase))
            ? LocalizationService.Current.Get(AppUiKeys.InvalidRequiredFieldType)
            : null;
    }

    public void ValidateRequiredFieldNames(RequiredFieldRuleRow row) =>
        row.FieldNamesValidationMessage =
            row.SelectedFieldNames.Any(field => !RequiredFieldRules.IsEditableField(field))
                ? LocalizationService.Current.Get(AppUiKeys.InvalidRequiredFieldNames)
                : null;

    private void ClearRequiredFieldValidation()
    {
        RequiredFieldError = string.Empty;
        foreach (var row in RequiredFieldRows)
        {
            row.FileTypeValidationMessage = null;
            row.FieldNamesValidationMessage = null;
        }
    }

    private RequiredFieldRuleRow? ValidateRequiredFieldRules()
    {
        foreach (var row in RequiredFieldRows)
        {
            ValidateRequiredFieldType(row);
            ValidateRequiredFieldNames(row);
        }

        var invalid = RequiredFieldRows.FirstOrDefault(row =>
            row.FileTypeValidationMessage is not null || row.FieldNamesValidationMessage is not null);
        RequiredFieldError = invalid is null
            ? string.Empty
            : LocalizationService.Current.Get(AppUiKeys.InvalidRequiredFields);
        return invalid;
    }
}
