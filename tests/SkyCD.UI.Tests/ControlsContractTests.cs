using SkyCD.Presentation.Localization;
using KnownPropertyKeys = SkyCD.SDK.Properties.KnownPropertyKeys;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using IconPacks.Avalonia;
using IconPacks.Avalonia.Lucide;
using SkyCD.App.Views;
using SkyCD.Documents;
using SkyCD.Documents.Collections;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.ViewModels;
using SkyCD.UI.Controls.Lists;
using SkyCD.UI.Controls.Properties;
using SkyCD.UI.Controls.SearchTextBox;
using SkyCD.UI.Controls.StatusBar;
using SkyCD.UI.Controls.Toolbars;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.UI.Tests;

public class ControlsContractTests
{
    [AvaloniaFact]
    public void ClassicToolbar_Items_AcceptsToolbarInterfaceTypes()
    {
        var toolbar = new ClassicToolbar();

        toolbar.Items.Add(new ClassicToolbarButton());
        toolbar.Items.Add(new ClassicToolbarSeparator());

        Assert.Equal(2, toolbar.Items.Count);
        Assert.All(toolbar.Items, item => Assert.IsAssignableFrom<IClassicToolbarItem>(item));
    }

    [AvaloniaFact]
    public void PropertiesList_ProjectsDictionaryIntoRows()
    {
        var list = new PropertiesList();
        list.PropertiesData = new Dictionary<string, object?>
        {
            ["Type"] = "Audio",
            ["Size"] = 414,
            ["Location"] = "Music"
        };

        Assert.Equal(3, list.PropertiesRows.Count);
        Assert.Contains(list.PropertiesRows, row => row.Key == "Type" && row.Value == "Audio");
        Assert.Contains(list.PropertiesRows, row => row.Key == "Size" && row.Value == "414");
        Assert.Contains(list.PropertiesRows, row => row.Key == "Location" && row.Value == "Music");
    }

    [AvaloniaTheory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    public void PropertiesList_AlignsHeaderAndRowDividersWithAndWithoutScrollbar(double scaling)
    {
        foreach (var (width, rowCount) in new[] { (411, 1), (411, 100), (640, 100), (640, 1) })
        {
            var table = new PropertiesList
            {
                PropertyHeader = "Property",
                ValueHeader = "Value",
                PropertiesData = Enumerable.Range(0, rowCount)
                    .ToDictionary(index => $"Property {index}", _ => (object?)"Value")
            };
            var window = new Window { Width = width, Height = 426, Content = table };
            try
            {
                window.SetRenderScaling(scaling);
                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var headerLabel = Assert.Single(table.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == "Property");
                var headerCell = Assert.IsType<Border>(headerLabel.GetVisualParent());
                var scrollViewer = Assert.Single(table.GetVisualDescendants().OfType<ScrollViewer>());
                Assert.Equal(rowCount > 1, scrollViewer.Extent.Height > scrollViewer.Viewport.Height);
                var rows = table.GetVisualDescendants().OfType<ListBoxItem>().ToArray();
                Assert.NotEmpty(rows);
                foreach (var row in rows)
                {
                    var cell = Assert.Single(row.GetVisualDescendants().OfType<Border>(),
                        border => border.BorderThickness == new Thickness(0, 0, 1, 1));
                    Assert.Equal(
                        headerCell.TranslatePoint(new Point(headerCell.Bounds.Width, 0), table)!.Value.X,
                        cell.TranslatePoint(new Point(cell.Bounds.Width, 0), table)!.Value.X);
                }
            }
            finally
            {
                window.Close();
            }
        }
    }

    [AvaloniaFact]
    public void CustomPropertiesTable_EditsTheClickedValueInPlaceAndCommits()
    {
        var source = new PropertiesCollection(new Dictionary<string, object?> { ["Existing"] = 42 });
        var viewModel = new PropertiesDialogViewModel("key", "name", "icon", "", source);
        viewModel.ApplyCustomPropertyDefaults([
            new CustomPropertyDocument { Name = "Existing", DefaultValue = "ignored" },
            new CustomPropertyDocument { Name = "Second", DefaultValue = "default" }
        ]);
        var (window, table) = ShowCustomProperties(viewModel);
        try
        {
            // Values are grid text until the row is edited; the editor stays hidden in every row.
            Assert.DoesNotContain(table.GetVisualDescendants().OfType<TextBox>(), textBox => textBox.IsEffectivelyVisible);
            Assert.Contains(table.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "42");
            Assert.Contains(table.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "default");
            Assert.Contains(table.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Existing");
            Assert.Same(viewModel.CustomProperties, table.Rows);
            Assert.Equal(42, viewModel.GetProperties()["Existing"]);

            var firstRow = RowContainer(table, viewModel.CustomProperties[0])!;
            var secondRow = RowContainer(table, viewModel.CustomProperties[1])!;
            var secondEditor = ClickValueCell(window, secondRow);
            Assert.Same(viewModel.CustomProperties[1], table.GetVisualDescendants().OfType<ListBox>().Single().SelectedItem);
            Assert.True(secondEditor.IsFocused);
            Assert.Equal("default", secondEditor.Text);
            Assert.Equal(secondEditor.Text!.Length, secondEditor.SelectionEnd);

            // Clicking the selected row's property cell only selects it.
            window.MouseDown(firstRow.TranslatePoint(new Point(4, 4), window)!.Value, MouseButton.Left);
            window.MouseUp(firstRow.TranslatePoint(new Point(4, 4), window)!.Value, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.False(viewModel.CustomProperties[0].IsEditing);
            Assert.False(viewModel.CustomProperties[1].IsEditing);
            Assert.DoesNotContain(table.GetVisualDescendants().OfType<TextBox>(), textBox => textBox.IsEffectivelyVisible);

            var firstEditor = ClickValueCell(window, firstRow);
            Assert.True(firstEditor.IsFocused);
            firstEditor.Text = "changed";
            Assert.Equal("changed", viewModel.CustomProperties[0].EditValue);
            Assert.Equal(42, viewModel.GetProperties()["Existing"]);
            Assert.Equal(42, source["Existing"]);

            // Tab commits the text and moves on, which is navigation rather than editing.
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Dispatcher.UIThread.RunJobs();
            Assert.False(viewModel.CustomProperties[0].IsEditing);
            Assert.Equal("changed", viewModel.CustomProperties[0].DefaultValue);

            var cancel = window.GetVisualDescendants().OfType<Button>().Single(button => button.IsCancel);
            cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(viewModel.DialogAccepted);
            Assert.Equal(42, source["Existing"]);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void PropertiesList_BindsFilteredRowsAndHidesEmptyTab()
    {
        var vm = new PropertiesDialogViewModel("key", "item", "icon", "note", new PropertiesCollection
        {
            ["nAmE"] = "item",
            [KnownPropertyKeys.RealDirectoryName] = "directory",
            ["Comment"] = "note",
            ["Comments"] = "imported note",
            [KnownPropertyKeys.FullName] = "/item"
        });
        var list = new PropertiesList();
        var tab = new TabItem { Content = list, DataContext = vm };
        using var listBinding = list.Bind(PropertiesList.PropertiesDataProperty, new Binding(nameof(vm.InfoProperties)));
        using var tabBinding = tab.Bind(TabItem.IsVisibleProperty, new Binding(nameof(vm.HasInfoTab)));
        var window = new Window { Content = tab };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.True(tab.IsVisible);
            Assert.Collection(list.PropertiesRows,
                row => { Assert.Equal("Comments", row.Key); Assert.Equal("imported note", row.Value); },
                row => { Assert.Equal("Full name", row.Key); Assert.Equal("/item", row.Value); });

            tab.DataContext = new PropertiesDialogViewModel("key", "item", "icon", "note", new PropertiesCollection
            {
                ["Name"] = "item",
                ["Comment"] = "note"
            });
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(list.PropertiesRows);
            Assert.False(tab.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void PropertiesList_DisplaysFormattedSizesAndPreservesOtherValues()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            var source = new PropertiesCollection { ["Size"] = "1536", ["FileSize"] = "1.5 MB", ["Attributes"] = "32" };
            var vm = new PropertiesDialogViewModel("key", "name", "icon", "", source);
            var list = new PropertiesList { PropertiesData = vm.InfoProperties };

            Assert.Contains(list.PropertiesRows, row => row.Key == "Size" && row.Value == "1.5 KB (1,536 bytes)");
            Assert.Contains(list.PropertiesRows, row => row.Key == "File size" && row.Value == "1.5 MB");
            Assert.Contains(list.PropertiesRows, row => row.Key == "Attributes" && row.Value == "Archive");
            Assert.Equal("1536", vm.GetProperties()["Size"]);
            Assert.Equal("32", vm.GetProperties()["Attributes"]);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [AvaloniaFact]
    public void CustomPropertiesTable_ScrollsAtMinimumSizeAndResizes()
    {
        var viewModel = new PropertiesDialogViewModel("key", "name", "icon", "", new PropertiesCollection());
        viewModel.ApplyCustomPropertyDefaults(Enumerable.Range(0, 40).Select(index =>
            new CustomPropertyDocument { Name = $"Property {index}", DefaultValue = $"Value {index}" }));
        var (window, table) = ShowCustomProperties(viewModel);
        try
        {
            var list = table.GetVisualDescendants().OfType<ListBox>().Single();
            var scroller = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            Assert.Equal(411, window.Bounds.Width);
            Assert.Equal(560, window.Bounds.Height);
            Assert.True(scroller.Extent.Width <= scroller.Viewport.Width);
            Assert.True(table.Bounds.Width < window.Bounds.Width);
            Assert.True(table.Bounds.Height < window.Bounds.Height);

            // Tab moves through every row in order and opens each row's editor as focus arrives.
            var firstEditor = ClickValueCell(window, RowContainer(table, viewModel.CustomProperties[0])!);
            Assert.Same(viewModel.CustomProperties[0], firstEditor.DataContext);
            for (var index = 0; index < viewModel.CustomProperties.Count; index++)
            {
                var focusedEditor = Assert.IsType<TextBox>(window.FocusManager?.GetFocusedElement());
                Assert.Same(viewModel.CustomProperties[index], focusedEditor.DataContext);
                Assert.True(viewModel.CustomProperties[index].IsEditing);
                window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
                Dispatcher.UIThread.RunJobs();
                Assert.False(viewModel.CustomProperties[index].IsEditing);
            }

            // Forty rows cannot fit, so reaching the last one scrolled the grid.
            Assert.True(scroller.Offset.Y > 0 || viewModel.CustomProperties[39].IsEditing);
            list.ScrollIntoView(viewModel.CustomProperties[39]);
            Dispatcher.UIThread.RunJobs();
            var lastEditor = ClickValueCell(window, RowContainer(table, viewModel.CustomProperties[39])!);
            lastEditor.Text = new string('x', 300);
            Dispatcher.UIThread.RunJobs();
            viewModel.CustomProperties[39].CommitEdit();
            Assert.Equal(lastEditor.Text, viewModel.GetProperties()["Property 39"]);
            Assert.True(scroller.Extent.Width <= scroller.Viewport.Width);

            window.Width = 700;
            window.Height = 600;
            Dispatcher.UIThread.RunJobs();
            Assert.True(table.Bounds.Width > 400);
            Assert.True(scroller.Extent.Width <= scroller.Viewport.Width);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CustomPropertiesTable_LocalizesHeadersAndHidesWhenEmpty()
    {
        var previousCulture = LocalizationService.Current.CurrentCulture;
        var viewModel = new PropertiesDialogViewModel("key", "name", "icon", "", new PropertiesCollection());
        Assert.False(viewModel.HasCustomProperties);
        viewModel.ApplyCustomPropertyDefaults([new CustomPropertyDocument { Name = "Name" }]);
        var (window, table) = ShowCustomProperties(viewModel);
        try
        {
            LocalizationService.Current.SetCulture(CultureInfo.GetCultureInfo("en"));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(LocalizationService.Current[AppUiKeys.Property], table.PropertyHeader);
            Assert.Equal(LocalizationService.Current[AppUiKeys.Value], table.ValueHeader);
            var englishHeader = table.PropertyHeader;

            LocalizationService.Current.SetCulture(CultureInfo.GetCultureInfo("lt"));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(LocalizationService.Current[AppUiKeys.Property], table.PropertyHeader);
            Assert.Equal(LocalizationService.Current[AppUiKeys.Value], table.ValueHeader);
            Assert.NotEqual(englishHeader, table.PropertyHeader);
        }
        finally
        {
            window.Close();
            LocalizationService.Current.SetCulture(previousCulture);
        }
    }

    [AvaloniaFact]
    public void PropertiesTable_RemainsReadOnlyAndCustomTabFollowsDefaults()
    {
        var source = new PropertiesCollection(new Dictionary<string, object?> { ["Format"] = "Audio" });
        var viewModel = new PropertiesDialogViewModel("key", "name", "icon", "", source);
        var window = new PropertiesWindow { DataContext = viewModel };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
            var customTab = Assert.IsType<TabItem>(tabs.Items[3]);
            Assert.False(customTab.IsVisible);

            tabs.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            var table = Assert.IsType<PropertiesList>(Assert.IsType<TabItem>(tabs.Items[1]).Content);
            Assert.Contains(table.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Format");
            Assert.Contains(table.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Audio");
            Assert.Empty(table.GetVisualDescendants().OfType<TextBox>());
            Assert.True(table.GetVisualDescendants().OfType<ListBoxItem>().Single().IsTabStop);

            viewModel.ApplyCustomPropertyDefaults([new CustomPropertyDocument { Name = "Custom" }]);
            Dispatcher.UIThread.RunJobs();
            Assert.True(customTab.IsVisible);
            viewModel.ApplyCustomPropertyDefaults([]);
            Dispatcher.UIThread.RunJobs();
            Assert.False(customTab.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CustomPropertiesTable_ConfirmRetainsUnchangedValues()
    {
        var source = new PropertiesCollection(new Dictionary<string, object?> { ["Number"] = 42 });
        var viewModel = new PropertiesDialogViewModel("key", "name", "icon", "", source);
        viewModel.ApplyCustomPropertyDefaults([
            new CustomPropertyDocument { Name = "Number" },
            new CustomPropertyDocument { Name = "New", DefaultValue = "default" }
        ]);
        var (window, table) = ShowCustomProperties(viewModel);
        try
        {
            var editor = ClickValueCell(window, RowContainer(table, viewModel.CustomProperties[1])!);
            editor.Text = "edited";
            viewModel.CustomProperties[1].CommitEdit();
            viewModel.ConfirmCommand.Execute(null);
            Assert.True(viewModel.DialogAccepted);
            Assert.Equal(42, viewModel.GetProperties()["Number"]);
            Assert.Equal("edited", viewModel.GetProperties()["New"]);
            Assert.Equal(42, source["Number"]);
            Assert.False(source.ContainsKey("New"));
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Realized row container; the headless ListBox does not resolve containers from the item.</summary>
    internal static ListBoxItem RowContainer(PropertiesList table, object item) =>
        table.GetVisualDescendants().OfType<ListBoxItem>()
            .Single(row => ReferenceEquals(row.DataContext, item));

    /// <summary>Clicks the value cell of a row the way a user does and returns the editor it opens.</summary>
    internal static TextBox ClickValueCell(Window window, ListBoxItem row)
    {
        var point = ValueCellPoint(window, row);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        return EditorOf(row);
    }

    /// <summary>A click pair on the value cell, as the grid recognizes a double-click.</summary>
    internal static TextBox DoubleClickValueCell(Window window, ListBoxItem row)
    {
        var point = ValueCellPoint(window, row);
        for (var click = 0; click < 2; click++)
        {
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        return EditorOf(row);
    }

    private static Point ValueCellPoint(Window window, ListBoxItem row)
    {
        var cell = row.GetVisualDescendants().OfType<Border>().Single(border => border.Classes.Contains("value-cell"));
        return cell.TranslatePoint(new Point(cell.Bounds.Width / 2, 4), window)!.Value;
    }

    private static TextBox EditorOf(ListBoxItem row) =>
        row.GetVisualDescendants().OfType<TextBox>().Single(textBox => textBox.IsEffectivelyVisible);

    private static (PropertiesWindow Window, PropertiesList Table) ShowCustomProperties(PropertiesDialogViewModel viewModel)
    {
        var window = new PropertiesWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
        tabs.SelectedIndex = 3;
        Dispatcher.UIThread.RunJobs();
        var table = Assert.IsType<PropertiesList>(Assert.IsType<TabItem>(tabs.Items[3]).Content);
        return (window, table);
    }

    [AvaloniaFact]
    public void DetailsListView_ExposesGenericBindableProperties()
    {
        var view = new DetailsListView();
        var source = new[] { "a", "b" };
        var selected = "b";
        var contextMenu = new ContextMenu();

        view.ItemsSource = source;
        view.SelectedItem = selected;
        view.ListMinWidth = 240;
        view.ListContextMenu = contextMenu;

        Assert.Equal(source, view.ItemsSource);
        Assert.Equal(selected, view.SelectedItem);
        Assert.Equal(240, view.ListMinWidth);
        Assert.Same(contextMenu, view.ListContextMenu);
    }

    [AvaloniaFact]
    public void BrowserItemsView_ExposesBindablePropertiesAndViewModeFlags()
    {
        var view = new BrowserItemsView();
        var source = new[] { "one", "two" };
        var selected = "two";
        var contextMenu = new ContextMenu();
        var columns = new[]
        {
            new BrowserDetailsColumn
            {
                Header = "Name",
                ValuePath = "Name",
                Width = new GridLength(100, GridUnitType.Pixel),
                HeaderAlignment = HorizontalAlignment.Center,
                ValueAlignment = HorizontalAlignment.Right
            }
        };

        view.ItemsSource = source;
        view.SelectedItem = selected;
        view.ListContextMenu = contextMenu;
        view.ListMinWidth = 280;
        view.BrowserGridItemWidth = 320;
        view.BrowserGridItemHeight = 90;
        view.DetailsColumns = columns;
        view.ViewMode = BrowserViewMode.Tiles;

        Assert.Equal(source, view.ItemsSource);
        Assert.Equal(selected, view.SelectedItem);
        Assert.Same(contextMenu, view.ListContextMenu);
        Assert.Equal(280, view.ListMinWidth);
        Assert.Equal(320, view.BrowserGridItemWidth);
        Assert.Equal(90, view.BrowserGridItemHeight);
        Assert.Same(columns, view.DetailsColumns);
        Assert.Equal(BrowserViewMode.Tiles, view.ViewMode);
        Assert.True(view.IsTilesMode);

        view.ViewMode = BrowserViewMode.List;
        Assert.False(view.IsTilesMode);
    }

    [AvaloniaFact]
    public void BrowserDetailsColumn_DefaultsAndInitValues_AreApplied()
    {
        var defaults = new BrowserDetailsColumn
        {
            Header = "Title",
            ValuePath = "Path"
        };

        Assert.Equal(new GridLength(1, GridUnitType.Star), defaults.Width);
        Assert.Equal(HorizontalAlignment.Left, defaults.HeaderAlignment);
        Assert.Equal(HorizontalAlignment.Left, defaults.ValueAlignment);

        var configured = new BrowserDetailsColumn
        {
            Header = "Size",
            ValuePath = "DisplaySize",
            Width = new GridLength(140, GridUnitType.Pixel),
            HeaderAlignment = HorizontalAlignment.Center,
            ValueAlignment = HorizontalAlignment.Right
        };

        Assert.Equal("Size", configured.Header);
        Assert.Equal("DisplaySize", configured.ValuePath);
        Assert.Equal(new GridLength(140, GridUnitType.Pixel), configured.Width);
        Assert.Equal(HorizontalAlignment.Center, configured.HeaderAlignment);
        Assert.Equal(HorizontalAlignment.Right, configured.ValueAlignment);
    }

    [AvaloniaFact]
    public void BrowserViewMode_EnumValues_AreStable()
    {
        Assert.Equal(0, (int)BrowserViewMode.Tiles);
        Assert.Equal(1, (int)BrowserViewMode.SmallIcons);
        Assert.Equal(2, (int)BrowserViewMode.LargeIcons);
        Assert.Equal(3, (int)BrowserViewMode.List);
        Assert.Equal(4, (int)BrowserViewMode.Details);
        Assert.Equal(
            System.Enum.GetValues<BrowserViewMode>().Select(mode => (mode.ToString(), (int)mode)),
            System.Enum.GetValues<SavedBrowserViewMode>().Select(mode => (mode.ToString(), (int)mode)));
    }

    [AvaloniaFact]
    public void StatusBar_ExposesBindableStatusAndProgressProperties()
    {
        var statusBar = new StatusBar
        {
            StatusText = "Ready",
            SecondaryStatusText = "3 matching entries",
            ProgressText = "50%",
            IsProgressVisible = true,
            ProgressValue = 50,
            ProgressMin = 10,
            ProgressMax = 90
        };

        Assert.Equal("Ready", statusBar.StatusText);
        Assert.Equal("3 matching entries", statusBar.SecondaryStatusText);
        Assert.Equal("50%", statusBar.ProgressText);
        Assert.True(statusBar.IsProgressVisible);
        Assert.Equal(50, statusBar.ProgressValue);
        Assert.Equal(10, statusBar.ProgressMin);
        Assert.Equal(90, statusBar.ProgressMax);
    }

    [AvaloniaFact]
    public void StatusBar_LayoutStructure_MatchesCompactLegacy22pxSpecification()
    {
        // The inset is a design token, and a control resolves the application dictionary only once it
        // has a resource scope, so the structure is read from a hosted instance.
        var statusBar = new StatusBar();
        var window = new Window { Content = statusBar };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Assert.Equal(22, statusBar.Height);
            Assert.Equal(22, statusBar.MinHeight);

            var border = Assert.IsType<Border>(statusBar.Content);
            Assert.Equal(new Avalonia.Thickness(0, 1, 0, 0), border.BorderThickness);
            Assert.Equal(new Avalonia.Thickness(4, 0), border.Padding);
            Assert.Equal(22, border.Height);

            var grid = Assert.IsType<Grid>(border.Child);
            Assert.Equal(6, grid.ColumnDefinitions.Count);
            Assert.Equal(GridUnitType.Star, grid.ColumnDefinitions[0].Width.GridUnitType);
            Assert.Equal(GridUnitType.Auto, grid.ColumnDefinitions[1].Width.GridUnitType);
            Assert.Equal(GridUnitType.Auto, grid.ColumnDefinitions[2].Width.GridUnitType);
            Assert.Equal(GridUnitType.Auto, grid.ColumnDefinitions[3].Width.GridUnitType);
            Assert.Equal(GridUnitType.Auto, grid.ColumnDefinitions[4].Width.GridUnitType);
            Assert.Equal(GridUnitType.Auto, grid.ColumnDefinitions[5].Width.GridUnitType);

            var progressBar = Assert.IsType<ProgressBar>(grid.Children[3]);
            Assert.Equal(100, progressBar.Width);
            Assert.Equal(14, progressBar.Height);
            var drawingBrush = Assert.IsType<Avalonia.Media.DrawingBrush>(progressBar.Foreground);
            Assert.Equal(Avalonia.Media.TileMode.Tile, drawingBrush.TileMode);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void StatusBar_McpLogoUsesStatusColorAndFollowsVisibility()
    {
        var statusBar = new StatusBar { McpStatusTooltip = "MCP server disabled" };
        var grid = Assert.IsType<Grid>(Assert.IsType<Border>(statusBar.Content).Child);
        var icon = Assert.IsType<Viewbox>(grid.Children[4]);
        var canvas = Assert.IsType<Canvas>(icon.Child);
        var logo = Assert.IsType<Avalonia.Controls.Shapes.Path>(Assert.Single(canvas.Children));

        Assert.NotNull(logo.Data);
        Assert.True(icon.IsVisible);
        Assert.Equal("MCP server disabled", AutomationProperties.GetName(icon));
        Assert.Equal(Avalonia.Media.Color.Parse("#9CA3AF"), Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(logo.Stroke).Color);

        statusBar.McpStatusColor = "#22C55E";
        Assert.Equal(Avalonia.Media.Color.Parse("#22C55E"), Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(logo.Stroke).Color);

        statusBar.IsMcpStatusVisible = false;
        Assert.False(icon.IsVisible);
    }

    [AvaloniaFact]
    public void StatusBar_NetworkIconAndAccessibleNameFollowConnectivity()
    {
        var statusBar = new StatusBar
        {
            IsNetworkOnline = true,
            NetworkStatusDescription = "Network available"
        };
        var grid = Assert.IsType<Grid>(Assert.IsType<Border>(statusBar.Content).Child);
        var indicators = Assert.IsType<Panel>(grid.Children[5]);
        var online = Assert.IsType<PackIconControl>(indicators.Children[0]);
        var offline = Assert.IsType<PackIconControl>(indicators.Children[1]);

        Assert.NotEqual(online.Kind, offline.Kind);
        Assert.True(online.IsVisible);
        Assert.False(offline.IsVisible);
        Assert.Equal("Network available", AutomationProperties.GetName(online));

        statusBar.IsNetworkOnline = false;
        statusBar.NetworkStatusDescription = "Offline";

        Assert.False(online.IsVisible);
        Assert.True(offline.IsVisible);
        Assert.Equal("Offline", AutomationProperties.GetName(offline));
    }

    [AvaloniaFact]
    public void ClassicToolbar_LayoutStructure_MatchesCompactLegacy25pxSpecification()
    {
        var toolbar = new ClassicToolbar();
        var window = new Window { Content = toolbar };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Assert.Equal(25, toolbar.Height);
            Assert.Equal(25, toolbar.MinHeight);

            var border = Assert.IsType<Border>(toolbar.Content);
            // The dock panel owns the single full-width divider, so a docked toolbar never paints a duplicate edge.
            Assert.Equal(default, border.BorderThickness);
            Assert.Equal(new Avalonia.Thickness(2, 1), border.Padding);
            Assert.Equal(25, border.Height);

            var dockPanel = Assert.IsType<DockPanel>(border.Child);
            var dragHandle = Assert.IsType<Border>(dockPanel.Children[0]);
            Assert.Same(toolbar.DragHandle, dragHandle);
            var grip = Assert.IsType<Avalonia.Controls.Shapes.Rectangle>(dragHandle.Child);
            Assert.Equal(3, grip.Width);
            Assert.Equal(14, grip.Height);
            var drawingBrush = Assert.IsType<Avalonia.Media.DrawingBrush>(grip.Fill);
            Assert.Equal(Avalonia.Media.TileMode.Tile, drawingBrush.TileMode);

            var itemsControl = Assert.IsType<ItemsControl>(dockPanel.Children[1]);
            Assert.Same(toolbar.Items, itemsControl.ItemsSource);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ClassicToolbar_GripDrag_CommitsOnlyChangedDockLayout()
    {
        var top = new ToolbarDockPanel();
        var bottom = new ToolbarDockPanel();
        var toolbar = new ClassicToolbar { Width = 60, TopDock = top, BottomDock = bottom };
        var neighbor = new ClassicToolbar { Width = 60 };
        top.Children.Add(toolbar);
        top.Children.Add(neighbor);
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        var window = new Window
        {
            Width = 300,
            Height = 200,
            Content = new DockPanel { Children = { top, bottom, new Border() } }
        };
        var drops = new List<ToolbarDockPanel>();
        toolbar.DockDropped += (_, dock, _) => drops.Add(dock);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var start = toolbar.DragHandle.TranslatePoint(new Point(2, 10), window)!.Value;
            window.MouseDown(start, MouseButton.Left);
            window.MouseUp(start, MouseButton.Left);
            Assert.Empty(drops);

            var reorder = new Point(140, start.Y);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(reorder, RawInputModifiers.LeftMouseButton);
            Assert.NotNull(toolbar.RenderTransform);
            Assert.Same(toolbar, top.Children[0]);
            Assert.Empty(drops);
            window.MouseUp(reorder, MouseButton.Left);
            Assert.Same(toolbar, top.Children[1]);
            Assert.Null(toolbar.RenderTransform);
            Assert.Equal(new[] { top }, drops);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(reorder.X, toolbar.DragHandle.TranslatePoint(new Point(2, 10), window)!.Value.X, precision: 0);
            Assert.Equal(neighbor.Bounds.Y, toolbar.Bounds.Y);

            start = toolbar.DragHandle.TranslatePoint(new Point(2, 10), window)!.Value;
            var fartherRight = new Point(205, start.Y);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(fartherRight, RawInputModifiers.LeftMouseButton);
            window.MouseUp(fartherRight, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(toolbar, top.Children[1]);
            Assert.Equal(fartherRight.X, toolbar.DragHandle.TranslatePoint(new Point(2, 10), window)!.Value.X, precision: 0);

            start = toolbar.DragHandle.TranslatePoint(new Point(2, 10), window)!.Value;
            var newRow = new Point(90, top.Bounds.Bottom + 10);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(newRow, RawInputModifiers.LeftMouseButton);
            Assert.Equal(newRow.Y - 10, toolbar.TranslatePoint(default, window)!.Value.Y, precision: 0);
            window.MouseUp(newRow, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(neighbor.Bounds.Bottom, toolbar.Bounds.Top);
            Assert.Equal(1, toolbar.DockRow);

            start = toolbar.DragHandle.TranslatePoint(new Point(2, 10), window)!.Value;
            var firstRow = new Point(115, reorder.Y);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(firstRow, RawInputModifiers.LeftMouseButton);
            window.MouseUp(firstRow, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(neighbor.Bounds.Top, toolbar.Bounds.Top);
            Assert.Equal(0, toolbar.DockRow);
            Assert.Equal(new[] { top, top, top, top }, drops);

            Dispatcher.UIThread.RunJobs();
            start = toolbar.DragHandle.TranslatePoint(new Point(2, 10), window)!.Value;
            var lowerEdge = new Point(20, window.Bounds.Height - 10);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(lowerEdge, RawInputModifiers.LeftMouseButton);
            window.MouseUp(lowerEdge, MouseButton.Left);
            Assert.Same(toolbar, Assert.Single(bottom.Children));
            Assert.Equal(new[] { top, top, top, top, bottom }, drops);

            Dispatcher.UIThread.RunJobs();
            start = toolbar.DragHandle.TranslatePoint(new Point(2, 10), window)!.Value;
            var outside = new Point(-10, start.Y);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(outside, RawInputModifiers.LeftMouseButton);
            window.MouseUp(outside, MouseButton.Left);
            Assert.Same(toolbar, Assert.Single(bottom.Children));
            Assert.Null(toolbar.RenderTransform);
            Assert.Equal(new[] { top, top, top, top, bottom }, drops);
        }
        finally
        {
            window.Close();
        }
    }

    [Theory]
    [InlineData("&New", "_New")]
    [InlineData("&Open", "_Open")]
    [InlineData("Į&rašyti", "Į_rašyti")]
    [InlineData("_New", "_New")]
    [InlineData("&&Save", "&Save")]
    [InlineData("File", "File")]
    [InlineData(null, null)]
    public void ClassicToolbarButton_MnemonicNormalization_NormalizesAmpersandAndUnderscore(string? input, string? expected)
    {
        var button = new ClassicToolbarButton { Text = input };
        Assert.Equal(expected, button.Text);
    }

    [AvaloniaFact]
    public void ClassicToolbarButton_ExecutesBoundCommand()
    {
        var executed = false;
        var command = new CommunityToolkit.Mvvm.Input.RelayCommand(() => executed = true);
        var button = new ClassicToolbarButton { Command = command };

        Assert.True(button.IsEnabled);
        button.Command.Execute(null);
        Assert.True(executed);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void SearchTextBox_DrawsTheSharedSearchGlyph(bool dark)
    {
        // Issue #1184: every search field shows the same magnifier at the same size, gap and
        // foreground. Each instance builds its own icon so two search fields never share one.
        var first = new SearchTextBox { Text = "query", PlaceholderText = "Search" };
        var second = new SearchTextBox { PlaceholderText = "Search" };

        var firstIcon = Assert.IsType<PackIconControl>(first.InnerLeftContent);
        var secondIcon = Assert.IsType<PackIconControl>(second.InnerLeftContent);
        Assert.NotSame(firstIcon, secondIcon);
        Assert.Equal(PackIconLucideKind.Search, firstIcon.Kind);

        var window = new Window
        {
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            Content = new StackPanel
            {
                Children = { first, second, new TextBox { Text = "plain" } }
            }
        };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(14, firstIcon.Width);
            Assert.Equal(14, firstIcon.Height);
            Assert.Equal(Application.Current!.FindResource("SkySearchIconMargin"), firstIcon.Margin);
            Assert.True(window.TryFindResource("ThemeForegroundBrush", window.ActualThemeVariant, out var themeForeground));
            Assert.Equal(themeForeground, firstIcon.GetValue(PackIconControl.ForegroundProperty));

            // Issue #1312: the glyph keeps the input inset on its left and one ramp step of air on
            // its right, so neither typed text nor the placeholder touches the magnifier.
            var gap = Assert.IsType<double>(Application.Current!.FindResource("SkySpaceXs"));
            var iconRight = firstIcon.TranslatePoint(new Point(firstIcon.Bounds.Width, 0), window)!.Value.X;
            var textPresenter = first.GetVisualDescendants().OfType<TextPresenter>().Single();
            var textLeft = textPresenter.TranslatePoint(new Point(0, 0), window)!.Value.X;
            var placeholder = second.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Name == "placeholder");
            Assert.Equal(0.8, placeholder.Opacity);
            Assert.Equal(themeForeground, placeholder.Foreground);
            var iconRightInEmpty = secondIcon.TranslatePoint(new Point(secondIcon.Bounds.Width, 0), window)!.Value.X;
            var placeholderLeft = placeholder.TranslatePoint(new Point(0, 0), window)!.Value.X;
            Assert.True(textLeft - iconRight >= gap, $"text starts {textLeft - iconRight}px after the glyph");
            Assert.True(placeholderLeft - iconRightInEmpty >= gap, $"placeholder starts {placeholderLeft - iconRightInEmpty}px after the glyph");

            // Search fields have two extra units of padding above and below the text.
            var plain = window.GetVisualDescendants().OfType<TextBox>().Single(box => box is not SearchTextBox);
            Assert.Equal(plain.Bounds.Height + 4, first.Bounds.Height, 0.5);

            Assert.Equal("query", first.Text);
            Assert.Equal("Search", first.PlaceholderText);
        }
        finally
        {
            window.Close();
        }
    }
}
