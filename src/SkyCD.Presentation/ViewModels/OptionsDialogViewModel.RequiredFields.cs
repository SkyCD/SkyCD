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

    private bool ValidateRequiredFieldRules()
    {
        var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var invalid = RequiredFieldRows.FirstOrDefault(row =>
            RequiredFieldRules.NormalizeFileType(row.FileType) is not { } type || !types.Add(type) ||
            SplitRequiredFieldNames(row.FieldNames).Any(field => !RequiredFieldRules.IsEditableField(field)));
        if (invalid is null)
        {
            RequiredFieldError = string.Empty;
            return true;
        }

        if (!FilteredSettingCategories.Any(category => category.Id == RequiredFieldsCategoryId))
        {
            SettingsSearchText = string.Empty;
        }

        SelectedSettingCategory = SettingCategories.First(category => category.Id == RequiredFieldsCategoryId);
        SelectedRequiredFieldRow = invalid;
        RequiredFieldError = LocalizationService.Current.Get(UiKeys.InvalidRequiredFields);
        return false;
    }

    private static IEnumerable<string> SplitRequiredFieldNames(string value) =>
        value.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase);
}
