using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using SkyCD.UI.Controls.Selectors.MultiSelectDropdown;

namespace SkyCD.Presentation.ViewModels;

public sealed partial class RequiredFieldRuleRow : ObservableObject
{
    public string FileType { get; set; } = string.Empty;

    public ObservableCollection<MultiSelectOptionItem> FieldOptions { get; } = [];

    [ObservableProperty] private string? fileTypeValidationMessage;

    [ObservableProperty] private string? fieldNamesValidationMessage;

    public IReadOnlyList<object> SelectedFieldValues
    {
        get => FieldOptions.Where(static option => option.IsSelected).Cast<object>().ToArray();
        set
        {
            foreach (var option in FieldOptions)
            {
                option.IsSelected = value.Contains(option);
            }
        }
    }

    private void OnOptionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MultiSelectOptionItem.IsSelected))
        {
            OnPropertyChanged(nameof(SelectedFieldValues));
        }
    }

    public IReadOnlyList<string> SelectedFieldNames =>
        FieldOptions
            .Where(static option => option.IsSelected)
            .Select(static option => option.Label)
            .ToArray();

    /// <summary>
    /// Replaces the offered choices and selects <paramref name="requiredNames"/>, keeping names that are no
    /// longer offered so a rule saved by an older version or a removed custom property never loses fields.
    /// </summary>
    public void ConfigureFields(IEnumerable<string> availableFields, IEnumerable<string> requiredNames)
    {
        var required = new HashSet<string>(
            requiredNames.Select(static name => name?.Trim() ?? string.Empty).Where(static name => name.Length > 0),
            StringComparer.OrdinalIgnoreCase);
        var names = availableFields
            .Concat(required)
            .Select(static name => name?.Trim() ?? string.Empty)
            .Where(static name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (names.SequenceEqual(FieldOptions.Select(static option => option.Label), StringComparer.Ordinal))
        {
            return;
        }

        foreach (var option in FieldOptions)
        {
            option.PropertyChanged -= OnOptionChanged;
        }

        FieldOptions.Clear();
        foreach (var name in names)
        {
            var option = new MultiSelectOptionItem { Label = name, IsSelected = required.Contains(name) };
            option.PropertyChanged += OnOptionChanged;
            FieldOptions.Add(option);
        }

        OnPropertyChanged(nameof(SelectedFieldValues));
    }
}
