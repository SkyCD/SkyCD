using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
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
            RequiredFieldRows.Add(new RequiredFieldRuleRow
            {
                FileType = rule.FileType,
                FieldNames = string.Join(Environment.NewLine, rule.Fields)
            });
        }

        SelectedRequiredFieldRow = RequiredFieldRows.FirstOrDefault();
        RequiredFieldError = string.Empty;
    }

    public List<RequiredFieldRuleDocument> GetRequiredFieldRules() => RequiredFieldRows.Select(row =>
        new RequiredFieldRuleDocument
        {
            FileType = RequiredFieldRules.NormalizeFileType(row.FileType) ?? row.FileType.Trim(),
            Fields = SplitRequiredFieldNames(row.FieldNames).ToList()
        }).ToList();

    [RelayCommand]
    private void AddRequiredFieldRule()
    {
        var row = new RequiredFieldRuleRow();
        RequiredFieldRows.Add(row);
        SelectedRequiredFieldRow = row;
    }

    [RelayCommand]
    private void RemoveRequiredFieldRule(RequiredFieldRuleRow row) => RequiredFieldRows.Remove(row);

    [RelayCommand]
    private void ResetRequiredFieldRules() => SetRequiredFieldRules(null);

    public void ValidateRequiredFieldType(RequiredFieldRuleRow row)
    {
        var type = RequiredFieldRules.NormalizeFileType(row.FileType);
        row.FileTypeValidationMessage = type is null || RequiredFieldRows.Any(other =>
            other != row && string.Equals(type, RequiredFieldRules.NormalizeFileType(other.FileType),
                StringComparison.OrdinalIgnoreCase))
            ? LocalizationService.Current.Get(UiKeys.InvalidRequiredFieldType)
            : null;
    }

    public void ValidateRequiredFieldNames(RequiredFieldRuleRow row) =>
        row.FieldNamesValidationMessage =
            SplitRequiredFieldNames(row.FieldNames).Any(field => !RequiredFieldRules.IsEditableField(field))
                ? LocalizationService.Current.Get(UiKeys.InvalidRequiredFieldNames)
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
            : LocalizationService.Current.Get(UiKeys.InvalidRequiredFields);
        return invalid;
    }

    private static IEnumerable<string> SplitRequiredFieldNames(string value) =>
        value.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase);
}
