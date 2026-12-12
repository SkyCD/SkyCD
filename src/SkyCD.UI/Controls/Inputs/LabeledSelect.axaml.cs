using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.UI.Localization;

namespace SkyCD.UI.Controls.Inputs;

/// <summary>A labeled dropdown with optional filtering and checkbox selection.</summary>
public sealed partial class LabeledSelect : UserControl
{
    public static readonly StyledProperty<string?> LabelProperty =
        LabeledInput.LabelProperty.AddOwner<LabeledSelect>();
    public static readonly StyledProperty<string?> TooltipProperty =
        LabeledInput.TooltipProperty.AddOwner<LabeledSelect>();
    public static readonly StyledProperty<LabeledTextBoxState> StateProperty =
        LabeledInput.StateProperty.AddOwner<LabeledSelect>();

    public static readonly StyledProperty<IEnumerable<SelectOption>?> OptionsProperty =
        AvaloniaProperty.Register<LabeledSelect, IEnumerable<SelectOption>?>(nameof(Options));
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<LabeledSelect, IEnumerable?>(nameof(ItemsSource));
    public static readonly StyledProperty<int> SelectedIndexProperty =
        AvaloniaProperty.Register<LabeledSelect, int>(nameof(SelectedIndex), -1, defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<object?> SelectedValueProperty =
        AvaloniaProperty.Register<LabeledSelect, object?>(nameof(SelectedValue), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<IReadOnlyList<object>?> SelectedValuesProperty =
        AvaloniaProperty.Register<LabeledSelect, IReadOnlyList<object>?>(nameof(SelectedValues), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<bool> ClearableProperty =
        AvaloniaProperty.Register<LabeledSelect, bool>(nameof(Clearable));
    public static readonly StyledProperty<bool> UseInputProperty =
        AvaloniaProperty.Register<LabeledSelect, bool>(nameof(UseInput));
    public static readonly StyledProperty<bool> MultipleProperty =
        AvaloniaProperty.Register<LabeledSelect, bool>(nameof(Multiple));
    public static readonly StyledProperty<string?> PlaceholderTextProperty =
        AvaloniaProperty.Register<LabeledSelect, string?>(nameof(PlaceholderText));

    private readonly List<(SelectOption Option, Button Row)> visibleOptions = [];
    private readonly TextBlock labelEvaluator = new();
    private BindingBase? displayMemberBinding;
    private IDisposable? displayMemberSubscription;
    private bool ready;

    private bool UsesIndex => Options is null && IsSet(SelectedIndexProperty);

    private object? SingleSelection => UsesIndex
        ? SelectedIndex >= 0 ? SelectedIndex : null
        : SelectedValue;

    public LabeledSelect()
    {
        InitializeComponent();
        SearchBox.AddHandler(PointerPressedEvent, OnSearchPointerPressed, RoutingStrategies.Tunnel);
        SearchBox.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);
        LostFocus += OnEditorLostFocus;
        ready = true;
        RefreshAutomation();
        RefreshSelection();
    }

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string? Tooltip
    {
        get => GetValue(TooltipProperty);
        set => SetValue(TooltipProperty, value);
    }

    public LabeledTextBoxState State
    {
        get => GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public static Avalonia.Data.Converters.IValueConverter ErrorStateFromTooltip => LabeledInput.ErrorStateFromTooltip;

    public IEnumerable<SelectOption>? Options
    {
        get => GetValue(OptionsProperty);
        set => SetValue(OptionsProperty, value);
    }

    /// <summary>Items to display when explicit <see cref="Options"/> are absent.</summary>
    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>Evaluates the display label for an item from <see cref="ItemsSource"/>.</summary>
    [AssignBinding]
    public BindingBase? DisplayMemberBinding
    {
        get => displayMemberBinding;
        set
        {
            displayMemberSubscription?.Dispose();
            displayMemberBinding = value;
            displayMemberSubscription = value is null ? null : labelEvaluator.Bind(TextBlock.TextProperty, value);
            if (ready)
            {
                RefreshOptions();
            }
        }
    }

    /// <summary>Zero-based selection for index-backed single selectors, or -1 when empty.</summary>
    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public object? SelectedValue
    {
        get => GetValue(SelectedValueProperty);
        set => SetValue(SelectedValueProperty, value);
    }

    /// <summary>The selected values in multiple mode. User changes publish a new list.</summary>
    public IReadOnlyList<object>? SelectedValues
    {
        get => GetValue(SelectedValuesProperty);
        set => SetValue(SelectedValuesProperty, value);
    }

    public bool Clearable
    {
        get => GetValue(ClearableProperty);
        set => SetValue(ClearableProperty, value);
    }

    public bool UseInput
    {
        get => GetValue(UseInputProperty);
        set => SetValue(UseInputProperty, value);
    }

    public bool Multiple
    {
        get => GetValue(MultipleProperty);
        set => SetValue(MultipleProperty, value);
    }

    public string? PlaceholderText
    {
        get => GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        WatchCollection(Options, true);
        WatchCollection(ItemsSource, true);
        WatchCollection(SelectedValues, true);
        RefreshSelection();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        OptionsPopup.IsOpen = false;
        WatchCollection(Options, false);
        WatchCollection(ItemsSource, false);
        WatchCollection(SelectedValues, false);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (!ready)
        {
            return;
        }

        if (change.Property == LabelProperty || change.Property == TooltipProperty ||
            change.Property == AutomationProperties.NameProperty || change.Property == AutomationProperties.HelpTextProperty ||
            change.Property == AutomationProperties.LabeledByProperty)
        {
            RefreshAutomation();
        }

        if (change.Property == OptionsProperty || change.Property == ItemsSourceProperty || change.Property == SelectedValuesProperty)
        {
            if (this.IsAttachedToVisualTree())
            {
                WatchCollection(change.OldValue, false);
                WatchCollection(change.NewValue, true);
            }
        }

        if (change.Property == OptionsProperty || change.Property == ItemsSourceProperty || change.Property == MultipleProperty || change.Property == UseInputProperty)
        {
            RefreshOptions();
        }
        else if (change.Property == SelectedValueProperty || change.Property == SelectedIndexProperty || change.Property == SelectedValuesProperty ||
                 change.Property == ClearableProperty || change.Property == PlaceholderTextProperty)
        {
            RefreshSelection();
        }
        else if (change.Property == IsEffectivelyEnabledProperty && !IsEffectivelyEnabled)
        {
            OptionsPopup.IsOpen = false;
        }
    }

    private void RefreshAutomation()
    {
        foreach (var editor in new Control[] { DropdownButton, SearchBox })
        {
            AutomationProperties.SetName(editor, AutomationProperties.GetName(this) ?? Label);
            AutomationProperties.SetHelpText(editor, AutomationProperties.GetHelpText(this) ?? Tooltip);
            AutomationProperties.SetLabeledBy(editor, AutomationProperties.GetLabeledBy(this));
        }
    }

    private void OnEditorLostFocus(object? sender, RoutedEventArgs e)
    {
        if (OptionsPopup.IsOpen)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!IsKeyboardFocusWithin && OptionsPopup.Child?.IsKeyboardFocusWithin != true)
                {
                    OptionsPopup.IsOpen = false;
                }
            }, DispatcherPriority.Input);
        }
    }

    private void WatchCollection(object? source, bool subscribe)
    {
        if (source is not INotifyCollectionChanged collection)
        {
            return;
        }

        if (subscribe)
        {
            collection.CollectionChanged += OnCollectionChanged;
        }
        else
        {
            collection.CollectionChanged -= OnCollectionChanged;
        }
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (ReferenceEquals(sender, Options) || ReferenceEquals(sender, ItemsSource))
        {
            RefreshOptions();
        }
        else
        {
            RefreshSelection();
        }
    }

    private IEnumerable<SelectOption> GetOptions()
    {
        if (Options is { } options)
        {
            return options;
        }

        return ItemsSource?.Cast<object?>().Select((item, index) =>
            new SelectOption(GetItemLabel(item), UsesIndex ? index : item)) ?? [];
    }

    private string GetItemLabel(object? item)
    {
        if (item is null)
        {
            return PlaceholderText ?? string.Empty;
        }

        if (DisplayMemberBinding is null)
        {
            return item.ToString() ?? string.Empty;
        }

        labelEvaluator.DataContext = item;
        var label = labelEvaluator.Text;
        labelEvaluator.DataContext = null;
        return label ?? string.Empty;
    }

    private void RefreshOptions()
    {
        visibleOptions.Clear();
        OptionRows.Children.Clear();
        if (OptionsPopup.IsOpen)
        {
            var query = UseInput ? SearchBox.Text?.Trim() ?? string.Empty : string.Empty;
            var matching = GetOptions().Where(option =>
                option.Label.Contains(query, StringComparison.CurrentCultureIgnoreCase));

            foreach (var group in matching.GroupBy(option => string.IsNullOrEmpty(option.Group) ? null : option.Group))
            {
                if (group.Key is { } heading)
                {
                    OptionRows.Children.Add(CreateGroupHeading(heading));
                }

                foreach (var option in group)
                {
                    var row = CreateOptionRow(option);
                    visibleOptions.Add((option, row));
                    OptionRows.Children.Add(row);
                }
            }
        }

        RefreshSelection();
    }

    private static Grid CreateGroupHeading(string heading)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*") };
        var label = new TextBlock { Text = heading, Classes = { "select-group" } };
        var trailingLine = new Border { Classes = { "select-group-line" } };

        Grid.SetColumn(label, 1);
        Grid.SetColumn(trailingLine, 2);
        row.Children.Add(new Border { Classes = { "select-group-line", "leading" } });
        row.Children.Add(label);
        row.Children.Add(trailingLine);
        return row;
    }

    private Button CreateOptionRow(SelectOption option)
    {
        Button row = Multiple ? new CheckBox() : new Button { Classes = { "text-action" } };
        row.Classes.Add("select-option");
        row.Content = new TextBlock { Text = option.Label, Classes = { "select-option-label" } };
        AutomationProperties.SetName(row, option.Label);
        row.Click += (_, _) => Select(option.Value);
        return row;
    }

    private void RefreshSelection()
    {
        IReadOnlyList<object> values = Multiple ? SelectedValues ?? [] : SingleSelection is { } value ? [value] : [];
        var labels = GetOptions().Where(option => values.Contains(option.Value)).Select(option => option.Label).ToArray();
        SelectionText.Text = labels.Length == 0 ? PlaceholderText : string.Join(", ", labels);
        DropdownButton.IsTabStop = !UseInput;
        SearchBox.PlaceholderText = OptionsPopup.IsOpen
            ? LocalizationService.Current.Get(UiKeys.Search)
            : SelectionText.Text;
        ToolTip.SetTip(UseInput ? SearchBox : DropdownButton,
            OptionsPopup.IsOpen || labels.Length == 0 ? null : SelectionText.Text);
        ClearButton.IsVisible = Clearable && values.Count > 0;
        SelectionText.Classes.Set("clearable", ClearButton.IsVisible);
        SearchBox.Classes.Set("clearable", ClearButton.IsVisible);

        foreach (var (option, row) in visibleOptions)
        {
            var selected = values.Contains(option.Value);
            if (row is CheckBox checkbox)
            {
                checkbox.IsChecked = selected;
            }
            else
            {
                row.Classes.Set("current", selected);
            }
        }
    }

    private void Select(object? value)
    {
        if (Multiple)
        {
            if (value is null)
            {
                return;
            }

            var values = SelectedValues ?? [];
            SetCurrentValue(SelectedValuesProperty, values.Contains(value)
                ? values.Where(selected => !Equals(selected, value)).ToArray()
                : [.. values, value]);
            return;
        }

        SetSingleSelection(value);
        CloseAndFocusField();
    }

    private void OnClearClick(object? sender, RoutedEventArgs e)
    {
        if (Multiple)
        {
            SetCurrentValue(SelectedValuesProperty, Array.Empty<object>());
        }
        else
        {
            SetSingleSelection(null);
        }

        CloseAndFocusField();
    }

    private void SetSingleSelection(object? value)
    {
        if (UsesIndex)
        {
            SetCurrentValue(SelectedIndexProperty, value is int index ? index : -1);
        }
        else
        {
            SetCurrentValue(SelectedValueProperty, value);
        }
    }

    private void OnDropdownClick(object? sender, RoutedEventArgs e)
    {
        if (OptionsPopup.IsOpen)
        {
            CloseAndFocusField();
        }
        else
        {
            OpenPopup();
        }
    }

    private void OpenPopup()
    {
        OptionsPopup.IsOpen = true;
        DropdownButton.IsChecked = true;
        RefreshOptions();
        Dispatcher.UIThread.Post(() =>
        {
            if (OptionsPopup.IsOpen)
            {
                if (UseInput)
                {
                    SearchBox.Focus();
                }
                else
                {
                    var currentRow = visibleOptions.FirstOrDefault(entry => Equals(entry.Option.Value, SingleSelection)).Row;
                    (currentRow ?? visibleOptions.FirstOrDefault().Row)?.Focus();
                }
            }
        }, DispatcherPriority.Input);
    }

    private void CloseAndFocusField()
    {
        OptionsPopup.IsOpen = false;
        if (UseInput)
        {
            SearchBox.Focus();
        }
        else
        {
            DropdownButton.Focus();
        }
    }

    private void OnPopupClosed(object? sender, EventArgs e)
    {
        DropdownButton.IsChecked = false;
        SearchBox.Text = null;
        visibleOptions.Clear();
        OptionRows.Children.Clear();
        RefreshSelection();
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (OptionsPopup.IsOpen)
        {
            RefreshOptions();
        }
        else if (UseInput && !string.IsNullOrEmpty(SearchBox.Text))
        {
            OpenPopup();
        }
    }

    private void OnSearchPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!OptionsPopup.IsOpen && e.GetCurrentPoint(SearchBox).Properties.IsLeftButtonPressed)
        {
            OpenPopup();
        }
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (OptionsPopup.IsOpen)
        {
            OnPopupKeyDown(sender, e);
        }
        else
        {
            OnDropdownKeyDown(sender, e);
        }
    }

    private void OnDropdownKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && !OptionsPopup.IsOpen)
        {
            OpenPopup();
            e.Handled = true;
        }
    }

    private void OnPopupKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseAndFocusField();
            e.Handled = true;
        }
        else if (e.Key is Key.Up or Key.Down)
        {
            var current = visibleOptions.FindIndex(entry => entry.Row.IsFocused);
            var next = current + (e.Key == Key.Down ? 1 : -1);
            if (next >= 0 && next < visibleOptions.Count)
            {
                var row = visibleOptions[next].Row;
                row.Focus();
                row.BringIntoView();
            }
            else if (next < 0 && UseInput)
            {
                SearchBox.Focus();
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Enter && SearchBox.IsFocused && visibleOptions.Count > 0)
        {
            Select(visibleOptions[0].Option.Value);
            e.Handled = true;
        }
    }
}
