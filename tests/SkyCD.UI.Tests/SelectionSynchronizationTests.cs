using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SkyCD.UI.Controls.Lists;
using Xunit;

namespace SkyCD.UI.Tests;

public class SelectionSynchronizationTests
{
    private static readonly BrowserDetailsColumn[] SampleColumns =
    [
        new() { Header = "Name", ValuePath = "Name" }
    ];

    private static List<BrowserViewModesTests.TestBrowserItem> CreateItems(int count = 6) =>
        Enumerable.Range(1, count)
            .Select(i => new BrowserViewModesTests.TestBrowserItem
            {
                Id = $"item-{i}",
                Name = $"Item {i:D2}.txt",
                DisplayType = "Document",
                DisplaySize = $"{i} KB"
            })
            .ToList();

    private static (Window Window, BrowserItemsView View) ShowBrowser(
        List<BrowserViewModesTests.TestBrowserItem> items,
        BrowserViewMode mode)
    {
        var view = new BrowserItemsView
        {
            ItemsSource = items,
            DetailsColumns = SampleColumns,
            ViewMode = mode
        };
        var window = new Window { Width = 600, Height = 400, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, view);
    }

    private static ListBox GetListBox(BrowserItemsView view, BrowserViewMode mode) => mode switch
    {
        BrowserViewMode.Details => view.FindControl<DetailsListView>("DetailsListView")!
            .FindControl<ListBox>("InnerListBox")!,
        BrowserViewMode.List => view.FindControl<ListBox>("ListModeListBox")!,
        _ => view.FindControl<ListBox>("IconGridListBox")!
    };

    private static string[] Ids(IEnumerable? selection) =>
        selection?.Cast<object>()
            .OfType<BrowserViewModesTests.TestBrowserItem>()
            .Select(item => item.Id)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray() ?? [];

    [AvaloniaFact]
    public void ProgrammaticSelection_AppliesToActiveControl_WithoutEchoingNotifications()
    {
        var items = CreateItems();
        var (window, view) = ShowBrowser(items, BrowserViewMode.Details);
        try
        {
            var notifications = new List<string>();
            view.PropertyChanged += (_, e) =>
            {
                if (e.Property == BrowserItemsView.SelectedItemProperty)
                {
                    notifications.Add("item");
                }
                else if (e.Property == BrowserItemsView.SelectedItemsProperty)
                {
                    notifications.Add("items");
                }
            };

            view.SelectedItem = items[3];
            var selection = new List<object> { items[1], items[3] };
            view.SelectedItems = selection;
            Dispatcher.UIThread.RunJobs();

            // Each programmatic assignment notifies once; the echo back from the list is suppressed.
            Assert.Equal(["item", "items"], notifications);

            var listBox = GetListBox(view, BrowserViewMode.Details);
            Assert.Equal(["item-2", "item-4"], Ids(listBox.SelectedItems));
            Assert.Contains(listBox.SelectedItem, new object[] { items[1], items[3] });
            Assert.Same(selection, view.SelectedItems);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ProgrammaticClearing_ClearsActiveControlSelection()
    {
        var items = CreateItems();
        var (window, view) = ShowBrowser(items, BrowserViewMode.Details);
        try
        {
            view.SelectedItem = items[2];
            view.SelectedItems = new List<object> { items[1], items[2] };
            Dispatcher.UIThread.RunJobs();

            var listBox = GetListBox(view, BrowserViewMode.Details);
            Assert.Equal(["item-2", "item-3"], Ids(listBox.SelectedItems));

            view.SelectedItems = new List<object>();
            view.SelectedItem = null;
            Dispatcher.UIThread.RunJobs();

            Assert.Empty(listBox.SelectedItems!.Cast<object>());
            Assert.Null(listBox.SelectedItem);
            Assert.Empty(view.SelectedItems!.Cast<object>());
            Assert.Null(view.SelectedItem);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(BrowserViewMode.Details)]
    [InlineData(BrowserViewMode.List)]
    [InlineData(BrowserViewMode.SmallIcons)]
    public void UserMultiSelection_PublishesToHostOncePerProperty(BrowserViewMode mode)
    {
        var items = CreateItems();
        var (window, view) = ShowBrowser(items, mode);
        try
        {
            var itemNotifications = 0;
            var itemsNotifications = 0;
            view.PropertyChanged += (_, e) =>
            {
                if (e.Property == BrowserItemsView.SelectedItemProperty)
                {
                    itemNotifications++;
                }
                else if (e.Property == BrowserItemsView.SelectedItemsProperty)
                {
                    itemsNotifications++;
                }
            };

            var listBox = GetListBox(view, mode);
            listBox.SelectedItem = items[2];
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(1, itemNotifications);
            Assert.Equal(1, itemsNotifications);
            Assert.Equal("item-3", ((BrowserViewModesTests.TestBrowserItem?)view.SelectedItem)?.Id);
            Assert.Equal(["item-3"], Ids(view.SelectedItems));

            listBox.Selection!.Select(4);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(["item-3", "item-5"], Ids(view.SelectedItems));
            Assert.Equal(["item-3", "item-5"], Ids(listBox.SelectedItems));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ViewModeTransition_AppliesSelectionToNewActiveControl()
    {
        var items = CreateItems();
        var (window, view) = ShowBrowser(items, BrowserViewMode.Details);
        try
        {
            view.SelectedItem = items[2];
            view.SelectedItems = new List<object> { items[1], items[2] };
            Dispatcher.UIThread.RunJobs();

            foreach (var mode in new[]
                     {
                         BrowserViewMode.List,
                         BrowserViewMode.Tiles,
                         BrowserViewMode.Details
                     })
            {
                view.ViewMode = mode;
                Dispatcher.UIThread.RunJobs();

                var listBox = GetListBox(view, mode);
                Assert.Equal(["item-2", "item-3"], Ids(listBox.SelectedItems));
                Assert.Equal(["item-2", "item-3"], Ids(view.SelectedItems));
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DetailsListView_ProgrammaticSelectionAppliesWithoutReplacingSelectionValues()
    {
        var items = CreateItems();
        var view = new DetailsListView { ItemsSource = items };
        var window = new Window { Width = 400, Height = 300, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var selection = new List<object> { items[1], items[4] };
            view.SelectedItem = items[4];
            view.SelectedItems = selection;
            Dispatcher.UIThread.RunJobs();

            var listBox = view.FindControl<ListBox>("InnerListBox")!;
            Assert.Equal(["item-2", "item-5"], Ids(listBox.SelectedItems));

            // The echoed SelectionChanged must not replace the value the caller supplied.
            Assert.Same(selection, view.SelectedItems);

            listBox.Selection!.Clear();
            listBox.SelectedItem = null;
            Dispatcher.UIThread.RunJobs();

            Assert.Empty(view.SelectedItems!.Cast<object>());
            Assert.Null(view.SelectedItem);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DetailsListView_UserSelectionPublishesSingleAndMultipleSelection()
    {
        var items = CreateItems();
        var view = new DetailsListView { ItemsSource = items };
        var window = new Window { Width = 400, Height = 300, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var listBox = view.FindControl<ListBox>("InnerListBox")!;
            listBox.SelectedItem = items[1];
            Dispatcher.UIThread.RunJobs();

            Assert.Same(items[1], view.SelectedItem);
            Assert.Equal(["item-2"], Ids(view.SelectedItems));

            listBox.Selection!.Select(3);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(["item-2", "item-4"], Ids(view.SelectedItems));
            Assert.Equal(["item-2", "item-4"], Ids(listBox.SelectedItems));
        }
        finally
        {
            window.Close();
        }
    }
}
