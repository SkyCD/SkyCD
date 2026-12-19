using SkyCD.Presentation.Localization;
using SkyCD.UI.Localization;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkyCD.Presentation.Marketplace;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Dialogs;

namespace SkyCD.App.Views;

public partial class OptionsWindow : Window
{
    private const double TargetWidth = 1024;
    private const double TargetHeight = 768;
    private const double ScreenUsageFactor = 0.9;
    private static readonly TimeSpan PluginRemovalAnimationDuration = TimeSpan.FromMilliseconds(180);
    private readonly SemaphoreSlim installErrorGate = new(1, 1);
    private bool hasOpened;
    private OptionsDialogViewModel? observedViewModel;
    private readonly Dictionary<string, Control> settingPages = new(StringComparer.Ordinal);
    private readonly HashSet<Control> outlinedSettings = [];

    private void OnMimeTypeLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is OptionsDialogViewModel { IsAddingMimeType: true, ShowMimeTypesSection: true } vm)
        {
            vm.ValidateMimeType();
        }
    }

    private void OnMimeExtensionsLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is OptionsDialogViewModel { IsAddingMimeType: true, ShowMimeTypesSection: true } vm)
        {
            vm.ValidateMimeExtensions();
        }
    }

    private void OnRequiredFieldTypeLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is OptionsDialogViewModel { ShowRequiredFieldsSection: true } vm &&
            sender is TextBox { DataContext: RequiredFieldRuleRow row })
        {
            vm.ValidateRequiredFieldType(row);
        }
    }

    private void OnRequiredFieldNamesLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is OptionsDialogViewModel { ShowRequiredFieldsSection: true } vm &&
            sender is Control { DataContext: RequiredFieldRuleRow row })
        {
            vm.ValidateRequiredFieldNames(row);
        }
    }

    private void OnOptionFieldLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not OptionsDialogViewModel vm || sender is not Control control)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (DataContext != vm || !control.IsEffectivelyVisible || control.IsKeyboardFocusWithin)
            {
                return;
            }

            switch (control.DataContext)
            {
                case CustomPropertyItemViewModel row when vm.ShowCustomPropertiesSection:
                    vm.ValidateCustomProperty(row);
                    break;
                case StatusVariantItemViewModel row when vm.ShowStatusesSection:
                    vm.ValidateStatus(row);
                    break;
                case ScanExclusionRuleItemViewModel row when vm.ShowScanRulesSection:
                    vm.ValidateScanRule(row);
                    break;
                case PluginRepositoryItemViewModel row when vm.IsPluginsSettingsCategorySelected:
                    vm.ValidatePluginRepository(row);
                    break;
            }
        });
    }

    public OptionsWindow()
    {
        InitializeComponent();
        InitializeDetailsColumnDrag();
        InitializeToolbarDrag();
        foreach (var page in this.GetLogicalDescendants().OfType<Control>())
        {
            if (page.Tag is string tag && tag.StartsWith("options:", StringComparison.Ordinal))
            {
                settingPages.Add(tag["options:".Length..], page);
            }
        }
        DataContextChanged += OnDataContextChanged;
        Width = TargetWidth;
        Height = TargetHeight;
        Opened += OnLoadPages;
        Closed += (_, _) =>
        {
            var vm = observedViewModel;
            DetachViewModel();
            vm?.Dispose();
        };
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (sender is not OptionsWindow window)
        {
            return;
        }

        DetachViewModel();
        if (window.DataContext is OptionsDialogViewModel vm)
        {
            observedViewModel = vm;
            vm.PropertyChanged += OnViewModelPropertyChanged;
            vm.PluginEnableRejected += OnPluginEnableRejected;
            vm.MarketplaceInstallFailed += OnMarketplaceInstallFailed;
            vm.ConfirmMarketplaceInstallAsync = ConfirmMarketplaceInstallAsync;
            vm.ConfirmPluginUninstallAsync = ConfirmPluginUninstallAsync;
            vm.AnimatePluginRemovalAsync = AnimatePluginRemovalAsync;
            foreach (var runtime in vm.RuntimeRows)
            {
                runtime.ConfirmRemoveAsync = () => ConfirmRuntimeRemoveAsync(runtime.Name);
                runtime.ShowInstallFailureAsync = error => ShowRuntimeInstallFailureAsync(runtime.Name, error);
            }
            vm.ShowPluginUninstallUnavailableAsync = ShowPluginUninstallUnavailableAsync;
            vm.CollectionsPage?.WatchCatalogChanges(action => Dispatcher.UIThread.Post(action));
            vm.SetSettingLabelSearch(MatchesSettingLabel);
        }
    }

    private void DetachViewModel()
    {
        if (observedViewModel is { } vm)
        {
            vm.PropertyChanged -= OnViewModelPropertyChanged;
            vm.PluginEnableRejected -= OnPluginEnableRejected;
            vm.MarketplaceInstallFailed -= OnMarketplaceInstallFailed;
            vm.ConfirmPluginUninstallAsync = null;
            vm.AnimatePluginRemovalAsync = null;
            foreach (var runtime in vm.RuntimeRows)
            {
                runtime.ConfirmRemoveAsync = null;
                runtime.ShowInstallFailureAsync = null;
            }
            vm.ShowPluginUninstallUnavailableAsync = null;
            observedViewModel = null;
        }
    }

    private void OnPluginEnableRejected(object? sender, string message)
    {
        // Let the switch binding finish rolling back before opening its modal dialog.
        Dispatcher.UIThread.Post(async () =>
        {
            if (IsVisible && ReferenceEquals(sender, observedViewModel))
            {
                var title = LocalizationService.Current.Get(AppUiKeys.Plugins);
                await QuestionDialog.AskAsync(title, message, QuestionButtons.Ok, icon: QuestionIcon.Error);
            }
        }, DispatcherPriority.Background);
    }

    private void OnMarketplaceInstallFailed(object? sender, string message)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            await installErrorGate.WaitAsync();
            try
            {
                if (IsVisible && ReferenceEquals(sender, observedViewModel))
                {
                    var title = LocalizationService.Current.Get(AppUiKeys.Failed);
                    await QuestionDialog.AskAsync(title, message, QuestionButtons.Ok, icon: QuestionIcon.Error);
                }
            }
            finally
            {
                installErrorGate.Release();
            }
        }, DispatcherPriority.Background);
    }

    private bool MatchesSettingLabel(string pageId, string query) =>
        query.Length > 0 && settingPages.TryGetValue(pageId, out var page) &&
        page.GetLogicalDescendants().OfType<Control>().Any(control => IsSettingMatch(control, query));

    private static string? GetSettingLabel(Control control) => control switch
    {
        TextBlock label => label.Text,
        CheckBox { Content: string label } => label,
        RadioButton { Content: string label } => label,
        Button { Content: string label } => label,
        _ => null
    };

    private static bool IsSettingMatch(Control control, string query) =>
        query.Length > 0 && GetSettingLabel(control)?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true;

    private void HighlightSettingMatches()
    {
        if (DataContext is not OptionsDialogViewModel vm) return;

        var query = vm.SettingsSearchText.Trim();
        Control? firstMatch = null;
        foreach (var page in settingPages.Values)
        {
            var labels = page.GetLogicalDescendants().OfType<Control>().ToArray();
            var matches = labels.Where(control => control.IsEffectivelyVisible && IsSettingMatch(control, query)).ToHashSet();
            foreach (var label in labels)
            {
                var match = matches.Contains(label);
                label.Classes.Set("optionsSearchMatch", match);
                label.Classes.Set("optionsSearchContext",
                    matches.Count > 0 && !match && !string.IsNullOrWhiteSpace(GetSettingLabel(label)));
                if (match && outlinedSettings.Add(label))
                {
                    var outline = new Border
                    {
                        BorderThickness = new Thickness(2),
                        IsHitTestVisible = false
                    };
                    outline[!Border.BorderBrushProperty] = new DynamicResourceExtension("ThemeAccentBrush");
                    outline[!Border.CornerRadiusProperty] = new DynamicResourceExtension("SkyCornerRadius");
                    AdornerLayer.SetAdorner(label, outline);
                }
            }
            firstMatch ??= labels.FirstOrDefault(matches.Contains);
        }

        foreach (var label in outlinedSettings.Where(label => !label.Classes.Contains("optionsSearchMatch")).ToArray())
        {
            AdornerLayer.SetAdorner(label, null);
            outlinedSettings.Remove(label);
        }
        firstMatch?.BringIntoView();
    }

    private async Task<bool> ConfirmMarketplaceInstallAsync(MarketplacePluginItem item)
    {
        var localization = LocalizationService.Current;
        return await QuestionDialog.AskAsync(
            localization.Get(AppUiKeys.Plugins),
            localization.Format(TextKeys.PluginInstallConfirmation, item.Title, item.Publisher),
            QuestionButtons.OkCancel,
            details: [item.SourceLabel, localization.Get(TextKeys.PluginRunsCodeNotice)],
            icon: QuestionIcon.Warning,
            actionLabel: item.PrimaryActionLabel) == QuestionResult.Ok;
    }

    private Task ShowPluginUninstallUnavailableAsync(string message) =>
        QuestionDialog.AskAsync(LocalizationService.Current.Get(AppUiKeys.Plugins), message,
            QuestionButtons.Ok, icon: QuestionIcon.Warning);

    private async Task ShowRuntimeInstallFailureAsync(string name, string error)
    {
        await installErrorGate.WaitAsync();
        try
        {
            if (IsVisible)
            {
                var localization = LocalizationService.Current;
                var message = localization.Format(AppUiKeys.RuntimeInstallFailed, name, error);
                await QuestionDialog.AskAsync(localization.Get(AppUiKeys.Failed), message, QuestionButtons.Ok,
                    icon: QuestionIcon.Error);
            }
        }
        finally
        {
            installErrorGate.Release();
        }
    }

    private static async Task<bool> ConfirmRuntimeRemoveAsync(string name)
    {
        var localization = LocalizationService.Current;
        return await QuestionDialog.AskAsync(localization.Get(AppUiKeys.Runtimes),
            localization.Format(AppUiKeys.RuntimeRemovePrompt, name), QuestionButtons.OkCancel,
            icon: QuestionIcon.Warning, actionLabel: localization.Get(AppUiKeys.RuntimeRemove)) == QuestionResult.Ok;
    }

    private async Task<bool> ConfirmPluginUninstallAsync(string prompt)
    {
        var localization = LocalizationService.Current;
        return await QuestionDialog.AskAsync(localization.Get(AppUiKeys.Plugins), prompt,
            QuestionButtons.OkCancel, icon: QuestionIcon.Warning,
            actionLabel: localization.Get(TextKeys.PluginUninstallAction)) == QuestionResult.Ok;
    }

    private async Task AnimatePluginRemovalAsync(OptionsPluginItem item)
    {
        var row = InstalledPluginsList.GetVisualDescendants().OfType<ListBoxItem>()
            .FirstOrDefault(container => ReferenceEquals(container.DataContext, item));
        if (row is null || row.Bounds.Height <= 0)
        {
            return;
        }

        row.IsHitTestVisible = false;
        row.ClipToBounds = true;
        row.MinHeight = 0;
        row.Height = row.Bounds.Height;
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);

        row.Transitions =
        [
            new DoubleTransition
            {
                Property = Visual.OpacityProperty,
                Duration = PluginRemovalAnimationDuration,
                Easing = new CubicEaseInOut()
            },
            new DoubleTransition
            {
                Property = Layoutable.HeightProperty,
                Duration = PluginRemovalAnimationDuration,
                Easing = new CubicEaseInOut()
            }
        ];
        row.Opacity = 0;
        row.Height = 0;
        await Task.Delay(PluginRemovalAnimationDuration);
    }

    private async void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(OptionsDialogViewModel.SettingsSearchText) or nameof(OptionsDialogViewModel.CurrentCategoryPath))
        {
            Dispatcher.UIThread.Post(HighlightSettingMatches, DispatcherPriority.Background);
        }

        if (sender is OptionsDialogViewModel vm &&
            e.PropertyName == nameof(OptionsDialogViewModel.DialogAccepted) &&
            vm.DialogAccepted)
        {
            Close(true);
        }
        else if (e.PropertyName == nameof(OptionsDialogViewModel.ShowPluginSettingsSection))
        {
            await LoadPluginPageIfVisibleAsync();
        }
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }

    private void OnPluginPathFieldLostFocus(object? sender, RoutedEventArgs e)
    {
        if (e.Source is TextBox && DataContext is OptionsDialogViewModel { IsPluginsSettingsCategorySelected: true } vm)
        {
            // Leaving the field commits the typed folder; typing itself never scans.
            vm.RescanPluginPathCommand.Execute(null);
        }
    }

    private void OnPluginPathBrowseRequested(object? sender, RoutedEventArgs e)
    {
        if (DataContext is OptionsDialogViewModel vm)
        {
            vm.BrowsePluginPathCommand.Execute(null);
        }
    }

    private void OnInstalledPluginCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (sender is not ToggleSwitch toggle)
        {
            return;
        }

        // A dependency rejection can roll back IsEnabled while the binding is writing to it.
        // Re-read the current row after that write completes, even if the control was reused.
        Dispatcher.UIThread.Post(() =>
        {
            if (toggle.DataContext is OptionsPluginItem plugin && toggle.IsChecked != plugin.IsEnabled)
            {
                BindingOperations.GetBindingExpressionBase(toggle, ToggleButton.IsCheckedProperty)?.UpdateTarget();
            }
        });
    }

    private void OnInstalledPluginsSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is OptionsDialogViewModel { SelectedPlugin: not null } vm)
        {
            vm.ShowInstalledPluginsCommand.Execute(null);
        }
    }

    private void OnMarketplacePluginsSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is OptionsDialogViewModel { SelectedMarketplacePlugin: not null } vm)
        {
            vm.ShowMarketplacePluginsCommand.Execute(null);
        }
    }

    private void OnCollectionMemberDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual source &&
            source.FindAncestorOfType<Button>(includeSelf: true) is null &&
            DataContext is OptionsDialogViewModel { CollectionsPage: { } collections } &&
            collections.NavigateToSelectedCommand.CanExecute(null))
        {
            collections.NavigateToSelectedCommand.Execute(null);
        }
    }

    private void OnCreateFirstCollectionClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is OptionsDialogViewModel { CollectionsPage: { } collections } &&
            collections.AddCollectionCommand.CanExecute(null))
        {
            collections.AddCollectionCommand.Execute(null);
        }
    }

    private void OnToolbarCommandDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is OptionsDialogViewModel { Toolbar: { AddCommand: var add } } && add.CanExecute(null))
        {
            add.Execute(null);
        }
    }

    private async void OnLoadPages(object? sender, EventArgs e)
    {
        hasOpened = true;
        HighlightSettingMatches();
        await LoadPluginPageIfVisibleAsync();
    }

    private async Task LoadPluginPageIfVisibleAsync()
    {
        if (hasOpened && DataContext is OptionsDialogViewModel { ShowPluginSettingsSection: true, SelectedPluginPage: { } page })
            await page.LoadAsync();
    }

    internal void FitToOwnerScreen(Window owner)
    {
        var screens = owner.Screens;
        var screen = screens.ScreenFromVisual(owner) ?? screens.Primary;
        if (screen is null)
        {
            return;
        }

        var scaling = screen.Scaling > 0 ? screen.Scaling : 1;
        var maxWidth = (screen.WorkingArea.Width / scaling) * ScreenUsageFactor;
        var maxHeight = (screen.WorkingArea.Height / scaling) * ScreenUsageFactor;

        Width = Math.Min(TargetWidth, maxWidth);
        Height = Math.Min(TargetHeight, maxHeight);
    }
}
